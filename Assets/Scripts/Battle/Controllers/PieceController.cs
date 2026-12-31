using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using OfficeOpenXml.FormulaParsing.Excel.Functions.Logical;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;

/// <summary>
/// 棋子控制器
/// </summary>
public partial class PieceController : MonoBehaviour
{
    [Header("引用")]
    //public string pieceName;
    public UnitAttrCenter unitAttrCenter; // 单位属性中心

    [FormerlySerializedAs("_rangeUI")] [SerializeField]
    public RangeUI rangeUI; // 范围UI

    public GameObject hightlightEffect; // 高亮特效

    [SerializeField] private PieceActionListPanel _actionListPanel; // 棋子动作列表面板

    [SerializeField] public PieceDisplay pieceDisplay;
    //public GameObject uiCanvas; // UI画布
    //public HitInfoPanel hitInfoPanel;

    [Header("配置")] [SerializeField] [ReadOnly]
    private PieceData _pieceData;

    public PieceData pieceData => _pieceData;
    [Min(0), Tooltip("0 使用棋子数据中的速度，否则覆盖此棋子的回合速度")]
    public float turnSpeedOverride; // 大于 0 时仅覆盖当前实例的回合速度。
    /// <summary>返回行动条每次累加的速度，依次使用实例覆盖、棋子配置及默认值 10。</summary>
    public float TurnSpeed => (turnSpeedOverride > 0 ? turnSpeedOverride :
        (pieceData != null && pieceData.speed > 0 ? pieceData.speed : 10f)) + SceneBattleDevice.SpeedBonus(this);

    public Player playerData;

    public int BattleLifeVersion { get; private set; } // Init后旧延迟回调不得影响复用棋子。
    private bool burstDeathQueued;
    protected bool HasQueuedBurstDeath => burstDeathQueued;
    private MemeUnitState memeState;
    /// <summary>当前战斗的模因暴露与抗性；棋子重新初始化时清除。</summary>
    public MemeUnitState MemeState => memeState ??= new MemeUnitState();

    public int pieceID; // 棋子ID

    [HideInInspector] public PlayerController player;


    [Header("状态")] public bool isPlayerPiece; // 是否是玩家棋子

    public bool isDead => unitAttrCenter.CurHealth <= 0; // 是否死亡

    //private bool _isDragging = false; // 是否正在拖拽

    //private Vector3 _originalPosition; // 原始位置

    private CaverSlot _curCaverSlot; // 当前绑定的点位
    public CaverSlot CurCaverSlot => _curCaverSlot;
    private LadderArea _curLadderArea; // 当前绑定的梯子区域

    // 当前攻击数据
    private bool _isAttacking = false; // 是否正在攻击
    private bool _isUsingSkill = false; // 是否正在使用技能
    public bool IsUsingSkill
    {
        get { return _isUsingSkill || _isAttacking || IsPerformingAction; }
    }

    public bool isUsingOrder;
    public bool isGrauding;// 正在警戒

    [SerializeField] [ReadOnly] private AttackPack _attackPack; // 当前正在使用的攻击
    protected SkillPack _curAttackPack;
    protected ActionType _curAtkType;
    private ItemData pendingAttackItem; // 瞄准中的道具，确认合法目标后才提交库存与 AP。

    [SerializeField] [ReadOnly] private SkillPack _skillPack; // 当前正在使用的技能
    //[SerializeField] [ReadOnly] private int _damage;
    //[SerializeField] [ReadOnly] private DamageType _damageType;

    public List<InteractArea> interactAreas = new(); // 可交互区域列表

    public List<ActionType> availableActions = new(); // 可用动作列表

    public List<SkillPack> availableSkills = new(); // 可用技能列表

    public List<PassiveType> availablePassives = new(); // 可用被动技能列表

    //public bool isActived = false; // 是否被激活

    public bool isIdle; // 是否处于待机状态

    public bool cantControl; // 无法被控制（眩晕等状态）
    public bool ableMove = true; // 是否能移动
    public bool deadNotDelete = false; // 死亡后不删除，用于剧情需要

    [LabelText("禁止参与夹击")] public bool disableFlank; // 场景实例限制，独立于临时的无法操控状态。
    public bool ableStrick; // 本轮剩余的夹击机会
    
    [FoldoutGroup("事件")] public UnityEvent OnInit;
    [FoldoutGroup("事件")] public UnityEvent OnTurnStart;
    [FoldoutGroup("事件")] public UnityEvent OnTurnEnd;
    [FoldoutGroup("事件")] public UnityEvent OnHurt;
    [FoldoutGroup("事件")] public UnityEvent OnDead;


    private SkillSystem.CharacterSkillManager passiveManager;

    public bool IsPerformingAction { get; private set; }
    private Coroutine combatRoutine;
    private int combatVersion;
    private PieceDisplay.Playback actionPlayback;
    private Tween projectileTween;
    private Tween hitShake;
    private Vector3 hitShakeOrigin;

    protected void CancelCombatAction()
    {
        pendingAttackItem = null;
        combatVersion++;
        if (actionPlayback != null && !actionPlayback.IsDone) pieceDisplay?.StopAnimation();
        actionPlayback = null;
        if (combatRoutine != null) StopCoroutine(combatRoutine);
        combatRoutine = null;
        projectileTween?.Kill();
        projectileTween = null;
        if (IsPerformingAction && !isPlayerPiece) rangeUI?.CloseRange();
        IsPerformingAction = false;
    }

    /// <summary>仅供战斗反应队列中止其持有的在途攻击，取消弹道及尚未提交的命中。</summary>
    internal void CancelBattleReaction() => CancelCombatAction();

    /// <summary>破盾停机立即取消尚未提交的攻击并停止导航，已结算的伤害不回滚。</summary>
    internal void InterruptForShutdown()
    {
        StopMovementAudio();
        CancelCombatAction();
        var navigation = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (navigation != null && navigation.isActiveAndEnabled && navigation.isOnNavMesh) navigation.ResetPath();
    }

    protected virtual void OnDisable()
    {
        ResetOutline();
        ResetCoverFeedback();
        StopMovementAudio();
        ReleaseSummonRegistration();
        ClearBurstHit();
        CancelCombatAction();
        StopHitShake();
        _isAttacking = _isUsingSkill = false;
        pieceDisplay?.StopAnimation();
    }

    protected void StopHitShake()
    {
        if (hitShake == null) return;
        hitShake.Kill();
        hitShake = null;
        if (pieceDisplay != null && pieceDisplay.pieceSpriteRenderer != null)
            pieceDisplay.pieceSpriteRenderer.transform.localPosition = hitShakeOrigin;
    }

    private void OnDestroy()
    {
        StopMovementAudio();
        ReleaseSummonRegistration();
        MemeState.ClearNetworkLinks();
        passiveManager?.UnregisterPiece(gameObject);
        BattleScene.Ins?.BM?.timedMemeStatuses.ClearForPiece(this);
    }

    public void Init(PlayerController player, PieceData pieceData = null)
    {
        ResetOutline();
        ResetCoverFeedback();
        StopMovementAudio();
        ReleaseSummonRegistration();
        BattleScene.Ins?.BM?.ReleaseExplosiveBody(transform);
        BattleScene.Ins?.BM?.ReleasePieceAnimations(this);
        ClearBurstHit();
        GetComponent<ExplosiveBarrel>()?.ResetBarrel();
        BattleLifeVersion++;
        GetComponent<SelfRevive>()?.ResetForReuse();
        burstDeathQueued = false;
        BattleScene.Ins?.BM?.timedMemeStatuses.ClearForPiece(this);
        MemeState.Reset();
        CancelCombatAction();
        StopHitShake();
        pieceDisplay?.ResetForReuse();
        passiveManager = BattleScene.Ins?.BM?.characterSkillManager;
        passiveManager?.UnregisterPiece(gameObject);
        this.player = player;
        rangeUI?.Bind(this);
        this.playerData = isPlayerPiece ? GM.Ins.PLAYERPROFILE.GetPlayer(pieceID - 1) : null;
        //unitAttrCenter.Init();
        /*if (isPlayerPiece)
        {
            availableActions.Add(ActionType.Move);
            availableActions.Add(ActionType.MeleeAttack);
            availableActions.Add(ActionType.RangedAttack);
            availableActions.Add(ActionType.Wait); // 待机
            //availableActions.Add(ActionType.Reload); // 装填
            availableActions.Add(ActionType.Skill); // 技能
            availableActions.Add(ActionType.Item);
            availableActions.Add(ActionType.GuardOrder);
        }*/

        //Debug.Log(_pieceDisplay.name);
        if (gameObject.activeInHierarchy) pieceDisplay?.ChangeDisplayState(PieceDisplayState.Idle);
        BattleScene.Ins?.BM?.PausePieceDisplay(pieceDisplay);
        if (pieceData != null)
        {
            _pieceData = pieceData;
            skillLoadout = isPlayerPiece && playerData != null ? playerData.skills ??= new SkillLoadoutState() : new SkillLoadoutState();
            RefreshConfiguredSkills();
            // 敌人按场景等级加载成长，玩家保持原属性初始化流程。
            if (this is EnemyController enemy)
                unitAttrCenter.SetEnemyData(_pieceData, enemy.Level);
            else
                unitAttrCenter.SetData(_pieceData, playerData);
            if (isPlayerPiece)//&& GM.Ins.pieceHPInherit
            {
                Player playerData = GM.Ins.PLAYERPROFILE.GetPlayer(pieceID - 1);
                if (playerData.curHealth < 0)
                /*{
                    // 只有当玩家当前血量大于0时才继承血量，否则按照默认值初始化，避免玩家死亡后再次进入战斗时棋子带着异常血量
                    unitAttrCenter.SetValues(playerData.curHealth, playerData.curMana
                        , playerData.curAmmo);
                }
                else if (playerData.curHealth == 0)
                {
                    // 默认初始化
                }
                else*/
                {
                    playerData.deadCount++;
                    // 触发角色死亡惩罚初始化：上一场战斗中死亡，这一场战斗中变成负伤状态
                    unitAttrCenter.SetHurtState();
                }
            }
        }
        else
        {
            unitAttrCenter.Init();
        }

        InitComp();
        //if (_actionListPanel != null) _actionListPanel.Init(this);
        isIdle = true;
        OnInit?.Invoke();
        if (passiveManager != null && passiveManager.IsInitialized && _pieceData != null)
            passiveManager.RegisterPiece(gameObject, _pieceData.passiveSkillTypes);
    }

    private void OnEnable()
    {
        pieceDisplay?.ChangeDisplayState(PieceDisplayState.Idle);
    }

    private void Update()
    {
        if (BattleScene.Ins != null && BattleScene.Ins.TM != null && BattleScene.Ins.TM.IsPaused) return;
        if (BattleScene.Ins != null && BattleScene.Ins.BM.HasExternalPlayerControl) return;
        if (BattleScene.Ins != null && BattleScene.Ins.BM.HasCombatPresentation) return;
        if (cantControl) return;
        if (!isPlayerPiece) return;
        if (!BattleScene.Ins.BM.CanControlPiece(this)) return;
        if (_isAttacking)
        {
            if (Input.GetMouseButtonDown(0))
            {
                rangeUI.RefreshPointerAim();
                CastAttack();
            }

            // 点击右键取消
            if (Input.GetMouseButtonDown(1))
            {
                _isAttacking = false;
                pendingAttackItem = null;
                rangeUI.CloseRange();
            }
        }

        if (_isUsingSkill)
        {
            if (Input.GetMouseButtonDown(0))
            {
                rangeUI.RefreshPointerAim();
                CastSkill();
            }

            // 点击右键取消
            if (Input.GetMouseButtonDown(1))
            {
                _isUsingSkill = false;
                rangeUI.CloseRange();
            }
        }

        if (isUsingOrder)
        {
            if (Input.GetMouseButtonDown(0))
            {
                CastOrder();
            }

            // 点击右键取消
            if (Input.GetMouseButtonDown(1))
            {
                isUsingOrder = false;
                rangeUI.CloseRange();
            }            
        }
    }

    public virtual void TurnStart()
    {
        //Debug.Log($"TurnStart: {gameObject.name}");
        OnTurnStart?.Invoke();
        if (isDead) return;
        unitAttrCenter.FullMovePoint();
        isIdle = false;
        BattleScene.Ins.UM.pieceInfoPanel.UpdateDisplay();
        // 恢复idle动画
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
        ableStrick = !disableFlank;
    }

    public void TurnEnd()
    {
        // if (_actionListPanel != null)
        // {
        //     _actionListPanel.gameObject.SetActive(false);
        // }
        BattleScene.Ins.UM.pieceActionListPanel.gameObject.SetActive(false);

        isIdle = true;
        OnTurnEnd?.Invoke();
        if (!isDead && gameObject.activeInHierarchy)
        {
            BattleScene.Ins.BM.characterSkillManager.NotifyTurnEnd(gameObject);
            BattleScene.Ins.BM.buffManager.ProcessBuffDurations(unitAttrCenter);
        }
    }

    // public void ShowActionList()
    // {
    //     if (!isPlayerPiece) return;
    //     //_actionListPanel.gameObject.SetActive(true);
    //     BattleScene.Ins.UM.pieceActionListPanel.ShowPanel(this);
    //     BattleScene.Ins.UM.pieceInfoPanel.OnSelectPiece(this);
    //     //BattleScene.Ins.UM.infoBox.ShowInfo(this);
    // }

    public void StartDrag()
    {
        if (!isPlayerPiece) return;
        //_actionListPanel.gameObject.SetActive(false);
        BattleScene.Ins.UM.pieceActionListPanel.gameObject.SetActive(false);
        //pieceDisplay.ChangeDisplayState(PieceDisplayState.Move);
        if (_curCaverSlot != null)
        {
            _curCaverSlot.LeaveSlot(transform);
            _curCaverSlot = null;
        }

        // if (_curLadderArea != null)
        // {
        //     _curLadderArea.LeaveSlot(this);
        //     _curLadderArea = null;
        // }
        //BattleScene.Ins.UM.pieceInfoPanel.OnSelectPiece(this);
        //BattleScene.Ins.UM.teamPanel.OnSelectPiece(pieceID);
    }

    /// <summary>结束拖动并刷新落点，不在停止时补播移动音效。</summary>
    public void StopDrag()
    {
        StopMovementAudio();
        //BattleScene.Ins.UM.infoBox.ShowInfo(this);
        if (!isPlayerPiece) return;
        CheckActionPos();
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
        // 等移动与反应表现全部完成后，由 UIManager 重建可用目录。
        BattleScene.Ins.UM.pieceInfoPanel.UpdateDisplay();
    }

    /// <summary>切换我方移动表现；脚步声由实际导航状态驱动，寻路失败不会提前播放。</summary>
    public void StartMove()
    {
        if (!isPlayerPiece) return;
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Move);
        //pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
    }

    /// <summary>立即停止脚步循环，再处理到达位置、区域及界面刷新。</summary>
    public void StopMove()
    {
        StopMovementAudio();
        CheckActionPos();
        CheckArea();
        // 不直接激活已清空绑定的旧菜单；行动展示协调器会在解锁后重新展开。
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
        BattleScene.Ins.UM.pieceInfoPanel.UpdateDisplay();
    }

    /// <summary>选中棋子，在收起范围预览后仍保留选中描边。</summary>
    public void OnSelect()
    {
        outlineSelected = true;
        rangeUI?.ShowSelect(true);
    }

    /// <summary>解除选中描边并退出当前操作，保留独立的悬停和目标提示。</summary>
    public void CancelSelect()
    {
        outlineSelected = false;
        Debug.Log("取消选择棋子");
        _isAttacking = false;
        pendingAttackItem = null;
        _isUsingSkill = false;
        isUsingOrder = false;
        rangeUI?.ShowSelect(false);
        if(!isGrauding) rangeUI?.CloseRange();
        // _actionListPanel.gameObject.SetActive(false);
        BattleScene.Ins.UM.pieceActionListPanel.gameObject.SetActive(false);
    }


    /// <summary>撤销只刷新交互与表现，不重放治疗区、陷阱或到达回调。</summary>
    internal void RefreshAfterMoveUndo()
    {
        _curCaverSlot = null;
        CheckActionPos(false);
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
        BattleScene.Ins.UM.OnPieceStateChance(this);
        BattleScene.Ins.UM.pieceInfoPanel.UpdateDisplay();
    }

    private bool CheckActionPos(bool applyEffects = true)
    {
        bool result = false;
        _curCaverSlot = null;
        interactAreas.Clear();
        Collider[] hitColliders = Physics.OverlapSphere(transform.position, 3f);
        foreach (var collider in hitColliders)
        {
            InteractArea interactArea = collider.transform.GetComponent<InteractArea>();
            if (interactArea != null && interactArea is not BombArea)
            {
                interactAreas.Add(interactArea);
                result = true;
            }

            LadderArea ladderSlot = collider.transform.GetComponent<LadderArea>();
            if (ladderSlot != null)
            {
                interactAreas.Add(ladderSlot);
                result = true;
            }

            HealArea healArea = collider.transform.GetComponent<HealArea>();
            if (healArea != null && applyEffects)
            {
                BattleScene.Ins.BM.ClearMoveUndo();
                healArea.AddBuffToUnit(this);
            }
        }

        return result;
    }

    public void CheckArea()
    {
        Collider[] hitColliders = Physics.OverlapSphere(transform.position, 3f);
        foreach (var collider in hitColliders)
        {
        }
    }

    public void StartNormalAttack(bool range = false)
    {
        if (isPlayerPiece && BattleScene.Ins.BM.Training != null && !BattleScene.Ins.BM.Training.AllowsAction(this, range ? ActionType.RangedAttack : ActionType.MeleeAttack)) return;
        if (IsPerformingAction) return;
        pendingAttackItem = null;
        _isAttacking = true;
        if (!range) // 近战攻击
        {
            _curAttackPack = _pieceData.MeleeAttack;
            if (isPlayerPiece) rangeUI?.ShowSkillRange(_curAttackPack);
            _curAtkType = ActionType.MeleeAttack;
            // _attackPack = new AttackPack(unitAttrCenter.attr.GetAtk(DamageType.Melee)
            //     , DamageType.Melee);
        }
        else // 远程攻击
        {
            if (unitAttrCenter.AmmoCount <= 0)
            {
                Debug.Log("弹药不足，无法进行远程攻击");
                _isAttacking = false;
                return;
            }

            //rangeUI?.ShowAttackRange(_pieceData.RangedAttack.rangeValue);
            _curAttackPack = _pieceData.RangedAttack;
            if (isPlayerPiece) rangeUI?.ShowSkillRange(_curAttackPack);
            _curAtkType = ActionType.RangedAttack;
            // _attackPack = new AttackPack(unitAttrCenter.attr.GetAtk(DamageType.Ranged)
            //     , DamageType.Ranged);
        }
    }

    /*private void CheckEnemy()
    {
        // 获取攻击目标点
        Vector3 atkPos = rangeUI.GetAtkPos();
        float attackRadius = 3f; // 可根据需要调整攻击半径
        int enemyLayer = LayerMask.GetMask("Enemy");

        // 检测球体范围内的所有敌人
        Collider[] hitColliders = Physics.OverlapSphere(atkPos, attackRadius);

        if (hitColliders.Length <= 0) return;
        foreach (var collider in hitColliders)
        {
            // 在这里处理攻击逻辑，比如对collider.transform进行伤害计算
            Debug.Log($"Attacked target: {collider.transform.name}");
            PieceController enemy = collider.transform.GetComponent<PieceController>();
            if (enemy != null && !enemy.isPlayerPiece)
            {
                if (!unitAttrCenter.CostMP()) return;
                Attack(enemy);
                // 结束攻击状态
                _isAttacking = false;
                rangeUI.CloseRange();
                return;
            }
        }
    }*/

    /// <summary>
    /// 夹击和警戒专用，直接发动普通攻击
    /// </summary>
    /// <param name="target"></param>
    /// <param name="range"></param>
    public void CastNormalAttack(PieceController target, bool range = false, bool isOrder = false)
    {
        if (IsPerformingAction || isDead || !BattleRelations.CanAttack(this, target) || !BuffManager.CanTarget(this, target)) return;
        var skill = range ? _pieceData.RangedAttack : _pieceData.MeleeAttack;
        var action = range ? ActionType.RangedAttack : ActionType.MeleeAttack;
        if (skill == null || (range && unitAttrCenter.AmmoCount <= 0) ||
            !BattleRangeRules.HasClearShot(this, skill, transform.position, target.transform.position)) return;
        // 我方穿透远程警戒与主动瞄准共用范围和逐目标墙体检查，夹击仍只打触发者。
        bool pierce = range && SkillTargeting.IsPiercingFan(this, skill);
        var targets = isPlayerPiece && !pierce ? new List<PieceController> { target }
            : SkillTargeting.Query(this, skill, target.transform.position);
        if (targets.Count == 0 || pierce && !targets.Contains(target)) return;
        if (range) unitAttrCenter.CostAmmo();
        _isAttacking = false;
        BeginCombatAction(skill, targets, target.transform.position,
            action, range ? PieceDisplayState.Shoot : PieceDisplayState.Attack, !isOrder, isMemeReaction: true);
    }

    private void CastAttack()
    {
        if (!_isAttacking || IsPerformingAction || isDead) return;
        var skill = _curAttackPack;
        var action = _curAtkType;
        var targets = new List<PieceController>(rangeUI.GetCurTargets);
        if (skill == null || (targets.Count == 0 && skill.target != SkillTarget.Area)) return;
        if (isPlayerPiece && BattleScene.Ins.BM.Training != null && !BattleScene.Ins.BM.Training.AllowsAttack(this, action, targets)) return;
        bool ranged = action == ActionType.RangedAttack;
        if (ranged && unitAttrCenter.AmmoCount <= 0) return;
        Vector3 position = rangeUI.SelectionPosition;
        if (skill.target == SkillTarget.Area && !BattleRangeRules.HasClearShot(this, skill, transform.position, position)) return;
        // 道具瞄准不预扣库存；确认时按菜单相同的 Item 费用一次性提交。
        if (action == ActionType.UseItem)
        {
            if (pendingAttackItem == null || !ItemAvailable(pendingAttackItem) ||
                !unitAttrCenter.TryCostBattleItem(pendingAttackItem.itemName)) return;
            pendingAttackItem = null;
        }
        else if (!unitAttrCenter.CostMP(action)) return;
        if (ranged) unitAttrCenter.CostAmmo();
        _isAttacking = false;
        rangeUI.CloseRange();
        BeginCombatAction(skill, targets, position, action,
            ranged ? PieceDisplayState.Shoot : PieceDisplayState.Attack);
    }

    /// <summary>
    /// 统一玩家、AI、夹击：检定展示结束 -> 攻击动画出手帧 -> 弹道到达 -> 伤害/受击。
    /// 参数与目标列表在开始时快照，不能被下一次选技能或关闭范围 UI 改写。
    /// </summary>
    protected void BeginCombatAction(SkillPack skill, List<PieceController> targets, Vector3 position,
        ActionType action, PieceDisplayState displayState, bool isFlank = false,
        CheckResult check = CheckResult.None, bool waitForRecognition = false, bool isMemeReaction = false)
    {
        if (IsPerformingAction || isDead || !isActiveAndEnabled) return;
        var battle = BattleScene.Ins.BM;
        if (battle.PlayerController.isBursting && !battle.IsBurstActor(this))
        {
            // 在播放反击和创建弹道前排队，复用后的目标不承接旧攻击。
            var captured = targets.ConvertAll(t => (target: t, life: t != null ? t.BattleLifeVersion : -1));
            if (battle.TryDeferBurstEffect(this, () =>
            {
                var valid = captured.FindAll(t => t.target != null && t.target.BattleLifeVersion == t.life &&
                    t.target.isActiveAndEnabled && !t.target.isDead).ConvertAll(t => t.target);
                if (captured.Count == 0 || valid.Count > 0)
                    BeginCombatAction(skill, valid, position, action, displayState, isFlank, check, waitForRecognition, isMemeReaction);
            })) return;
        }
        IsPerformingAction = true;
        combatVersion++;
        BattleScene.Ins.UM.pieceActionListPanel.gameObject.SetActive(false);
        combatRoutine = StartCoroutine(CombatActionRoutine(skill, new List<PieceController>(targets),
            position, action, displayState, isFlank, check, waitForRecognition, isMemeReaction));
    }

    private IEnumerator CombatActionRoutine(SkillPack skill, List<PieceController> targets, Vector3 position,
        ActionType action, PieceDisplayState displayState, bool isFlank, CheckResult check, bool waitForRecognition, bool isMemeReaction)
    {
        int version = combatVersion;
        var memeAction = BattleScene.Ins.BM.memeService.BeginAction(this, skill, isFlank || isMemeReaction);
        BattleScene.Ins.BM.Training?.OnAttackCommitted(memeAction.Action, action, targets);
        try
        {
            // 让协程句柄先归属本动作；等待检定窗口关闭，包含结果展示阶段。
            yield return null;
            var diceManager = BattleScene.Ins.BM.diceCheckManager;
            // 普攻和敌方入口也可能使用识别技能；已计算的检定结果不得重复掷骰。
            if (skill.isRecognitionCheck && check == CheckResult.None && targets.Count > 0)
            {
                check = diceManager.ModeRecognitionCheck(this, targets[0]);
                waitForRecognition = true;
            }
            while (waitForRecognition && diceManager.IsPresenting) yield return null;
            if (isDead || !isActiveAndEnabled || version != combatVersion) yield break;
            // 确认攻击时准备并保存被动倍率；进攻分析的检定也必须在攻击动画前展示完毕。
            float passiveMultiplier = BattleScene.Ins.BM.PrepareAttackMultiplier(this, targets, skill, position);
            while (diceManager.IsPresenting) yield return null;
            if (isDead || !isActiveAndEnabled || version != combatVersion) yield break;
            // 范围预览与攻击动画共用目标朝向，避免敌人预告攻击时仍背对目标。
            CheckFace(position - transform.position);
            if (!isPlayerPiece)
            {
                // 预览属于当前动作，AI/回合调度在这 0.8 秒内保持等待。
                var preview = BattleScene.Ins.BM.skillManager.EnsureRangeUI(this);
                preview?.ShowPreview(this, skill, position);
                yield return new WaitForSeconds(0.8f);
                preview?.CloseRange();
                if (isDead || !isActiveAndEnabled || version != combatVersion) yield break;
            }
            if (displayState == PieceDisplayState.Skill || !isPlayerPiece) PlayAudio(skill);
            else PlayAudio(action);
            bool impactDone = false;
            bool launched = false;
            Action impact = () =>
            {
                if (impactDone || version != combatVersion) return;
                impactDone = true;
                if (this == null || isDead || !isActiveAndEnabled || BattleScene.Ins == null) return;
                ShowSkillImpact(skill, position);
                BattleScene.Ins.BM.PieceSkill(this, targets, skill, position, action, check, isFlank, memeAction,
                    preparedPassiveMultiplier: passiveMultiplier);
                if (this is EnemyController enemy)
                    enemy.enemyCanvas?.hpBarUI.UpdateMpIcons(unitAttrCenter.CurMovePoint);
            };
            UnityAction release = () =>
            {
                if (launched || version != combatVersion || isDead || !isActiveAndEnabled) return;
                launched = true;
                projectileTween = ShootBolt(position, skill.bulletVFXType, impact, skill.ProjectileSpeed);
            };
            PieceDisplay.Playback animation = null;
            if (pieceDisplay != null && pieceDisplay.isActiveAndEnabled)
                animation = pieceDisplay.PlayAction(displayState, release, skill.animationIndex, skill.skillId);
            else release();
            actionPlayback = animation;

            while (!impactDone || (animation != null && !animation.IsDone))
            {
                if (isDead || (animation != null && animation.IsCancelled)) yield break;
                // 外部回收/销毁弹道只取消本次动作，不补发已取消的伤害。
                if (launched && !impactDone && (projectileTween == null || !projectileTween.IsActive())) yield break;
                yield return null;
            }
            // 不靠固定秒数猜测受击何时结束；聚能保持最后一帧不算仍在播放。
            while (BattleScene.Ins.BM.HasPendingRecognitionSettlement || HasPendingReaction(targets) ||
                (skill.IsWitness && diceManager.IsPresenting) ||
                (pieceDisplay != null && pieceDisplay.IsPlayingOneShot))
            {
                if (isDead) yield break;
                yield return null;
            }
        }
        finally
        {
            if (!isPlayerPiece) rangeUI?.CloseRange();
            if (actionPlayback != null && !actionPlayback.IsDone) pieceDisplay?.StopAnimation();
            actionPlayback = null;
            projectileTween?.Kill();
            projectileTween = null;
            IsPerformingAction = false;
            combatRoutine = null;
            BattleScene.Ins?.BM?.Training?.OnAttackFinished(memeAction.Action);
        }
    }

    private static bool HasPendingReaction(List<PieceController> targets)
    {
        foreach (var target in targets)
            if (target != null && target.gameObject.activeInHierarchy && target.pieceDisplay != null &&
                target.pieceDisplay.IsPlayingOneShot) return true;
        return false;
    }

    private void ShowSkillImpact(SkillPack skill, Vector3 position)
    {
        if (skill.skillVFXType == ItemType.NONE) return;
        var fx = ObjectPool.Ins.GenerateObject(skill.skillVFXType,
            position + Vector3.up * 0.1f, Quaternion.identity);
        if (fx == null || !skill.isRotate) return;
        Vector3 dir = (position - transform.position).normalized;
        float angle = Mathf.Atan2(dir.z, dir.x) * Mathf.Rad2Deg;
        fx.transform.rotation = Quaternion.Euler(45, -45, angle + 90f);
    }

    private MeshRenderer burstHitMarker; // 无受击图的目标借用现有场地标记。
    private bool lethalBurstHit; // 只合并同一生命先前的直接受击，不吞掉其他来源致死前的反馈。
    internal bool HoldingBurstHit { get; private set; }
    internal Tween HitShake => hitShake;

    internal void CancelReleasedPresentation()
    {
        StopHitShake();
        pieceDisplay?.StopAnimation();
    }

    internal void ClearBurstHit()
    {
        lethalBurstHit = HoldingBurstHit = burstDeathQueued = false;
        if (burstHitMarker != null) burstHitMarker.gameObject.SetActive(false);
        pieceDisplay?.CancelBurstFreeze();
    }

    /// <summary>直接命中先登记受击，再由原死亡流程登记致死表现。扣血和通知不在回调内重算。</summary>
    internal void HoldBurstHit(bool lethal)
    {
        var battle = BattleScene.Ins.BM;
        if (!battle.TryDeferBurstEffect(this, () =>
        {
            // 后续段致死时仅在致死位置播放一次受击。
            if (!lethal && lethalBurstHit) return;
            lethalBurstHit = false;
            HoldingBurstHit = false;
            if (burstHitMarker != null) burstHitMarker.gameObject.SetActive(false);
            pieceDisplay?.StopAnimation();
            Hurt();
        })) return;
        lethalBurstHit |= lethal;
        if (HoldingBurstHit) return;
        HoldingBurstHit = true;
        StopHitShake();
        pieceDisplay?.FreezeBurstFirstFrame(PieceDisplayState.Hit);
        if (pieceDisplay == null || pieceDisplay.pieceSpriteRenderer == null ||
            pieceDisplay.hitSprite == null || pieceDisplay.hitSprite.Count == 0 || pieceDisplay.hitSprite[0] == null)
            BattleRangeStyle.ShowDisc(ref burstHitMarker, transform, transform.position + Vector3.up * .12f, .85f, BattleRangeStyle.Attack);
    }

    /// <summary>棋子受击表现入口；没有角色渲染器的爆炸物仍发送受击事件。</summary>
    public virtual void Hurt()
    {
        BattleScene.Ins.TM.RequestHitStop();
        int life = BattleLifeVersion;
        OnHurt?.Invoke();
        if (this == null || !isActiveAndEnabled || life != BattleLifeVersion) return;
        Debug.Log($"{this.name} 受伤");
        if (pieceDisplay == null || !pieceDisplay.isActiveAndEnabled || pieceDisplay.pieceSpriteRenderer == null) return;
        pieceDisplay.ChangeDisplayState(PieceDisplayState.Hit, !isDead);

        // TODO: 根据受伤的数值改变振动的强度
        StopHitShake();
        hitShakeOrigin = pieceDisplay.pieceSpriteRenderer.transform.localPosition;
        hitShake = pieceDisplay.pieceSpriteRenderer.transform.DOShakePosition(0.5f, 0.8f)
            .OnComplete(StopHitShake);
        BattleScene.Ins.UM.pieceInfoPanel.UpdateDisplay();
        //if (uiCanvas != null) uiCanvas.SetActive(true);
        ShowHighlight(false);
    }

    public virtual void Dead()
    {
        StopMovementAudio();
        if (HasQueuedBurstDeath) return;
        MemeState.ClearNetworkLinks();
        BattleScene.Ins?.BM?.timedMemeStatuses.ClearForPiece(this);
        CancelCombatAction();
        StopHitShake();
        if (TryGetComponent<ExplosiveBarrel>(out var barrel) && barrel.selfDestroy) barrel.DisableTarget();
        if (DeferBurstDeath(CompleteDeath)) return;
        CompleteDeath();
    }

    /// <summary>死亡立即撤销行动与状态，死亡事件及表现排到聚能释放期；同一生命只登记一次。</summary>
    protected bool DeferBurstDeath(Action complete)
    {
        if (burstDeathQueued) return true;
        if (!BattleScene.Ins.BM.TryDeferBurstEffect(this, () => { burstDeathQueued = false; complete(); })) return false;
        burstDeathQueued = true;
        return true;
    }

    private void CompleteDeath()
    {
        BattleScene.Ins.TM.RequestHitStop();
        Debug.Log($"{this.name} 死亡");
        int life = BattleLifeVersion;
        OnDead?.Invoke();
        if (this == null || !isActiveAndEnabled || life != BattleLifeVersion) return;
        // 普通桶由引信负责回收，提前停用会撤销刚刚登记的爆炸。
        if (deadNotDelete || GetComponent<ExplosiveBarrel>()?.OwnsRecovery == true) return;
        if (pieceDisplay == null || !pieceDisplay.isActiveAndEnabled)
        {
            gameObject.SetActive(false);
            return;
        }

        pieceDisplay.ChangeDisplayState(PieceDisplayState.Death, false, -1, () =>
        {
            BattleScene.Ins.BM.PlayerCheckWin();
        });
    }

    /// <summary>
    /// 重新装填弹药
    /// </summary>
    public void ReloadAmmo()
    {
        Debug.Log("重新装填弹药");
        unitAttrCenter.FullAmmo();
        PlayAudio(ActionType.Reload);
        BattleScene.Ins.BM.tipTextManager.ShowReloadAmmo(this.transform);
    }

    public void StartSkillAttack(SkillPack skillPack)
    {
        if (skillPack == null || !CanUseTrainingSkill(skillPack)) return;
        if (skillPack.IsOrbitalStrike && !SkillAvailable(skillPack)) return;
        if (isPlayerPiece && BattleScene.Ins.BM.Training != null && !BattleScene.Ins.BM.Training.AllowsAction(this, ActionType.Skill)) return;
        if (IsPerformingAction) return;
        pendingAttackItem = null;
        if (!unitAttrCenter.HasMana(unitAttrCenter.GetSkillManaCost(skillPack)))
        {
            Debug.Log("能量不足");
            return;
        }

        _isUsingSkill = true;
        if (isPlayerPiece) rangeUI?.ShowSkillRange(skillPack);
        _skillPack = skillPack;
    }

    private bool CanUseTrainingSkill(SkillPack skill) => skill.skillId != SkillPack.AdultGreenHackId ||
        BattleScene.Ins?.BM?.AppleTraining?.CanUseForcedTakeover(this) == true;

    public bool SkillAvailable(SkillPack skillPack)
    {
        if (skillPack == null || !CanUseTrainingSkill(skillPack)) return false;
        if (skillPack.IsOrbitalStrike && BattleScene.Ins?.BM?.OrbitalSupport?.CanRequest(this, skillPack) != true) return false;
        if (!BarrierEmitter.CanUse(this, skillPack)) return false;
        if (!unitAttrCenter.HasMana(unitAttrCenter.GetSkillManaCost(skillPack))) return false;
        if (!unitAttrCenter.HasItem(skillPack.consumeItems)) return false;
        return true;
    }

    /// <summary>
    /// 发动技能
    /// </summary>
    public virtual void CastSkill()
    {
        var skill = _skillPack;
        if (skill == null || !_isUsingSkill || IsPerformingAction || isDead) return;
        if (skill.IsOrbitalStrike)
        {
            if (rangeUI.PreviewSkill == skill && rangeUI.GetSkillTransform() != null)
                TryRequestOrbitalStrike(skill, rangeUI.SelectionPosition);
            return;
        }
        if ((skill.isDelaySkill || skill.target == SkillTarget.Area) &&
            !BattleRangeRules.HasClearShot(this, skill, transform.position, rangeUI.SelectionPosition)) return;
        Transform atkPos = rangeUI.GetSkillTransform();
        if (skill.isDelaySkill)
        {
            if (atkPos == null || !unitAttrCenter.TryCostSkill(skill)) return;
            NotifySkillUsed(skill);
            BattleScene.Ins.BM.RestoreDelaySkill(this, skill, rangeUI.SelectionPosition);
            _isUsingSkill = false;
            rangeUI.CloseRange();
            return;
        }
        var targets = new List<PieceController>(rangeUI.GetCurTargets);
        if (targets.Count == 0 && skill.target != SkillTarget.Area && skill.target != SkillTarget.Self) return;
        Vector3 position = rangeUI.SelectionPosition;
        if (!unitAttrCenter.TryCostSkill(skill)) return;
        _isUsingSkill = false;
        rangeUI.CloseRange();
        CheckResult check = CheckResult.None;
        bool recognition = skill.isRecognitionCheck && targets.Count > 0;
        if (recognition) check = BattleScene.Ins.BM.diceCheckManager.ModeRecognitionCheck(this, targets[0]);
        BeginCombatAction(skill, targets, position, ActionType.Skill, PieceDisplayState.Skill,
            check: check, waitForRecognition: recognition);
        NotifySkillUsed(skill);
    }


    // 更新朝向
    protected void NotifySkillUsed(SkillPack skill)
    {
        ComponentEquipment.OnSkillUsed(this, skill);
        BattleScene.Ins.BM.characterSkillManager.NotifyCastActiveSkill(gameObject);
    }
    public void CheckFace(Vector3 direction)
    {
        if (pieceDisplay == null || pieceDisplay.pieceSpriteRenderer == null) return;
        // 如果targetPos在当前棋子左侧，则朝向左侧，否则朝向右侧，更新piece display
        // 由于棋子式斜45站立的，所以应该同时计算x轴和z轴
        if (direction.x < -direction.z)
        {
            pieceDisplay.FaceRight(!isPlayerPiece);
        }
        else //if (direction.x > 0)
        {
            pieceDisplay.FaceRight(isPlayerPiece);
        }
    }

    /// <summary>读取对应普攻射程；未配置该攻击时返回零，供AI跳过不可用攻击。</summary>
    public float GetRange(bool isNormalAtk)
    {
        var skill = isNormalAtk ? _pieceData?.MeleeAttack : _pieceData?.RangedAttack;
        return skill?.rangeValue ?? 0f;
    }

    public virtual void ShowHighlight(bool option)
    {
        outlineTargeted = option;
        rangeUI?.ShowHighlight(option);
        if (hightlightEffect != null) hightlightEffect.SetActive(option);
        //if(!option) hitInfoPanel?.gameObject.SetActive(false);
    }

    //[Button("测试发射火箭")]
    public void TestShoot(Transform targetTransform)
    {
        Vector3 targetPos = targetTransform.position;
        ShootBolt(targetPos, ItemType.ROCKET);
    }
    
    /// <summary>出手时发射，有弹道按距离和速度飞行，到达才回调；取消或缺资源不补发命中。</summary>
    protected Tween ShootBolt(Vector3 tagetPos, ItemType itemType, Action arrived = null, float speed = SkillPack.DefaultProjectileSpeed * SkillPack.ProjectileSpeedMultiplier)
    {
        if (itemType == ItemType.NONE)
        {
            arrived?.Invoke();
            return null;
        }
        if (speed <= 0f || float.IsNaN(speed) || float.IsInfinity(speed))
        {
            Debug.LogWarning("弹道速度必须为有限正数，本次发射取消。", this);
            return null;
        }
        Vector3 startPos = transform.position + Vector3.up * 1.5f;
        Vector3 targetPosFixed = tagetPos + Vector3.up * 1.5f;
        var projectile = ObjectPool.Ins.GenerateObject(itemType, startPos, Quaternion.identity);
        if (projectile == null)
        {
            Debug.LogWarning("弹道资源缺失，本次发射取消，不结算命中。", this);
            return null;
        }
        // 本次飞行负责回收，取消预制体通用寿命，防止减速期间提前回收。
        projectile.GetComponent<LifeTime>()?.CancelExpiry();
        Transform bolt = projectile.transform;
        //bolt.LookAt(tagetPos);
        // 计算方向并设置bolt的rotation，使其x轴指向目标点
        Vector3 direction = (targetPosFixed - startPos).normalized;
        if (direction != Vector3.zero)
        {
            // 让bolt的forward（z轴）指向目标点，然后旋转90度使x轴指向目标
            bolt.rotation = Quaternion.LookRotation(direction) * Quaternion.Euler(0, -90, 0);
        }
        bool recycled = false;
        Action recycle = () =>
        {
            if (recycled) return;
            recycled = true;
            if (projectile != null) ObjectPool.Ins.HideObject(projectile);
        };
        float duration = Vector3.Distance(startPos, targetPosFixed) / speed; // 按实际直线路径计时，距离越远到达越晚。
        if (duration <= 0f) { arrived?.Invoke(); recycle(); return null; }
        return bolt.DOMove(targetPosFixed, duration).SetEase(Ease.Linear)
            .SetUpdate(UpdateType.Normal, false)
            .SetLink(projectile, LinkBehaviour.KillOnDisable)
            .OnComplete(() => { arrived?.Invoke(); recycle(); })
            .OnKill(() => recycle());
    }

    // ======= 道具 ====== //
    public bool ItemAvailable(ItemData itemData)
    {
        if (itemData == null) return false;
        if (!unitAttrCenter.HasMP(ActionType.Item)) return false;
        switch (itemData.useType)
        {
            case UseType.InBattle:
                return true;
            case UseType.WhenEnergyNotFull:
                if (unitAttrCenter.ManaPoint >= unitAttrCenter.MaxManaPoint)
                    return false;
                break;
            case UseType.OutOfBattle:
                return false;
                break;
            case UseType.WhenHpNotFull:
                if (unitAttrCenter.CurHealth >= unitAttrCenter.MaxHealth)
                    return false;
                break;
            case UseType.WhenStaminaNotFull:
                if (unitAttrCenter.CurMovePoint >= unitAttrCenter.MaxMovePoint)
                    return false;
                break;
            default:
                return true;
        }

        return true;
    }

    /// <summary>战斗道具入口；攻击型仅进入瞄准，其余道具付款成功后生效，取消瞄准不消耗库存。</summary>
    public void UseItem(ItemData itemData)
    {
        if (IsPerformingAction || isDead || !ItemAvailable(itemData)) return;
        var items = new List<ItemPack>() { new ItemPack(itemData.itemName, 1) };
        if (!unitAttrCenter.HasItem(items)) return;
        if (itemData.useType == UseType.ActiveInBattle)
        {
            SkillPack skillPack = GM.Ins.DM.skillPackListSO.GetSkillPack(itemData.skillPack);
            if (skillPack != null) StartItemAttack(itemData, skillPack);
            return;
        }
        // 行动状态可能阻断付款；库存和回复效果都必须等待 AP 提交成功。
        if (!unitAttrCenter.TryCostBattleItem(itemData.itemName)) return;
        switch (itemData.itemName)
        {
            case ItemName.通用作战平台_CW179:
                break;
            case ItemName.魔女兵器:
                break;
            case ItemName.UX210_枪骑兵:
                break;
            case ItemName.能量包: // 回复能量
                unitAttrCenter.AddMana(3);
                break;
            case ItemName.医疗单元I型:
                unitAttrCenter.Heal(100);
                break;
            case ItemName.专速达:
                unitAttrCenter.AddMP(3);
                break;
            case ItemName.礼盒:
                break;
            case ItemName.修复集群:
                unitAttrCenter.FullHealth();// 回复满血
                break;
            case ItemName.能量包S:
                unitAttrCenter.AddMana(9);
                break;

            default:
                throw new ArgumentOutOfRangeException();
        }
        
    }
    
    private void StartItemAttack(ItemData item, SkillPack skillPack)
    {
        pendingAttackItem = item;
        _isAttacking = true;
        _curAttackPack = skillPack;
        _curAtkType = ActionType.UseItem;
        rangeUI?.ShowSkillRange(_curAttackPack);
    }

    // ======= 插件 ====== //

    /// <summary>
    /// 初始化插件系统
    /// </summary>
    private void InitComp()
    {
        componentBonuses.Clear();
        componentPlayerAttributes = ReadPlayerAttributes();
        RefreshComponents();
    }

    private readonly Dictionary<BuffAttrType, float> componentBonuses = new();
    private readonly HashSet<PassiveType> componentPassives = new();
    private int[] componentPlayerAttributes;

    private int[] ReadPlayerAttributes()
    {
        var result = new int[5];
        if (playerData != null)
            for (int i = 0; i < result.Length; i++) result[i] = playerData.AccessAttribute(i, AttrOp.Get);
        return result;
    }

    public void RefreshComponents()
    {
        foreach (var bonus in componentBonuses) unitAttrCenter.AddBuffAttr(bonus.Key, -bonus.Value);
        componentBonuses.Clear();
        foreach (var passive in componentPassives) availablePassives.Remove(passive);
        componentPassives.Clear();
        RefreshConfiguredSkills();
        RefreshPlayerAttributeBonuses();
        foreach (var data in ComponentEquipment.Equipped(playerData))
        {
            if (data.effectType == ComponentEffect.PassiveEffect && data.passiveType != PassiveType.None &&
                !availablePassives.Contains(data.passiveType))
            {
                availablePassives.Add(data.passiveType);
                componentPassives.Add(data.passiveType);
            }
            if (data.battleBonuses == null) continue;
            foreach (var bonus in data.battleBonuses)
            {
                if (bonus == null || bonus.attribute == BuffAttrType.None) continue;
                componentBonuses.TryGetValue(bonus.attribute, out float old);
                componentBonuses[bonus.attribute] = old + bonus.value;
                unitAttrCenter.AddBuffAttr(bonus.attribute, bonus.value);
            }
        }
        _isUsingSkill = false;
        if (BattleScene.Ins?.UM != null) BattleScene.Ins.UM.OnPieceStateChance(this);
    }

    /// <summary>按当前有效属性差值刷新战斗数值，不补满资源、不取消正在执行的动作。</summary>
    internal void RefreshPlayerAttributeBonuses()
    {
        var attributes = ReadPlayerAttributes();
        if (componentPlayerAttributes != null && playerData != null)
            unitAttrCenter.RefreshPlayerAttributes(componentPlayerAttributes, attributes);
        componentPlayerAttributes = attributes;
        if (BattleScene.Ins?.UM != null) BattleScene.Ins.UM.OnPieceStateChance(this);
    }

    /// <summary>
    /// 被选中时
    /// </summary>
    public virtual void OnBeTarget(PieceController attacker, SkillPack skillPack)
    {
    }

    private OrderProfile _orderProfile;
    /// <summary>只进入警戒方向选择，不支付AP；确认时才走统一费用及行动前状态入口。</summary>
    public void StartOrderGraud(OrderProfile orderProfile)
    {
        if (orderProfile == null || rangeUI == null || isDead) return;
        _orderProfile = orderProfile;
        rangeUI.ShowOrderRange(orderProfile);
        isUsingOrder = true;
    }
    /// <summary>确认警戒时按配置支付一次AP；状态中断保留已付AP，未成功确认不建立指令。</summary>
    public void CastOrder()
    {
        if (!isUsingOrder || _orderProfile == null || isDead) return;
        if (!unitAttrCenter.CostMP(ActionType.GuardOrder))
        {
            isUsingOrder = false;
            _orderProfile = null;
            rangeUI.CloseRange();
            return;
        }
        Debug.Log($"确认指令:{_orderProfile.orderName}");
        BattleScene.Ins.BM.orderManager.ConfirmOrder(this, _orderProfile,rangeUI.fanRoot.transform.localRotation);
        isUsingOrder = false;
        isGrauding = true;
        _orderProfile = null;
    }

    public virtual void OnCloseHitInfo()
    {
    }

    // ======= 音效 ======= //

    /// <summary>播放非移动行动的单次音效；移动音效只由导航持有的循环句柄控制。</summary>
    public void PlayAudio(ActionType actionType)
    {
        if (_pieceData == null || actionType == ActionType.Move)
        {
            return;
        }

        if (_pieceData.actionSounds.ContainsKey(actionType))
        {
            AudioClip clip = _pieceData.actionSounds[actionType];
            GM.Ins.AM.PlayClip(clip);
        }
    }

    public void PlayAudio(SkillPack skillPack)
    {
        if (skillPack.skillSound != null)
        {
            GM.Ins.AM.PlayClip(skillPack.skillSound);
        }
    }


    [HideInInspector] public GameObject outlineEffect; // 兼容旧预制体的描边子物体，复用时保持关闭。

    private void LateUpdate()
    {
        RefreshOutline();
        RefreshCoverFeedback();
    }
}
