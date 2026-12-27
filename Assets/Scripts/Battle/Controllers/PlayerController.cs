using System.Collections.Generic;
using DG.Tweening;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using UnityEngine.UI;


public class PlayerController : SerializedMonoBehaviour
{
    public List<PieceController> pieces = new();
    public List<PieceController> keyPieces = new(); // 关键棋子，全部死亡后直接失败
    [ReadOnly] public bool isInTurn; // 普通或聚能行动期间是否允许玩家输入。
    [ReadOnly] public bool isBursting; // 是否处于聚能状态

    private readonly BurstGauge burstGauge = new(); // 统一持有聚能余额、容量与冷却规则。
    [ShowInInspector, ReadOnly] public float burstCharge => burstGauge.Charge;
    [ShowInInspector, ReadOnly] public float maxBurstCharge => burstGauge.Capacity;
    [ShowInInspector, ReadOnly] public int BurstCooldown => burstGauge.Cooldown; // 剩余普通棋子回合数。
    [ReadOnly, LabelText("动力脊等级（读取存档）")] public int powerSpineLevel;
    [LabelText("关卡聚能类型（未指定时读取目录）")] public BattleBurstStageKind burstStageKind;
    [LabelText("强制使用序章/教学基础聚能")] public bool forceDefaultBurstCapacity;
    public bool ableBurst => burstGauge.Ready && !isBursting;
    public int AffordableBurstActors => burstGauge.AffordableActors;

    /// <summary>回合恢复仅归还聚能余额与冷却，不重新初始化档案或设施。</summary>
    internal System.Action CaptureBurstTurnState()
    {
        var restore = burstGauge.CaptureTurnState();
        return () => { restore(); isBursting = false; totalDamage = 0; burstTarget = null; RefreshBurstUI(); };
    }

    [ReadOnly] public int totalDamage; // 对单一敌人造成的总伤害数值
    [ReadOnly] public PieceController burstTarget; // 当前聚能回合攻击的单一目标敌人

    [SerializeField] private UnityEngine.UI.Text burstAmount;
    [Header("UI")] public Image burstChargeBarFill; // 角色信息区的聚能读数。
    [SerializeField] private Image centralBurstFill; // 右下角固定的聚能操作条，沿用原序列化引用。
    internal RectTransform BurstGauge => centralBurstFill != null ? centralBurstFill.transform.parent as RectTransform : null;

    private float originWidth = 1842.2f;

    [FoldoutGroup("事件")] public UnityEvent OnInit;
    [FoldoutGroup("事件")] public UnityEvent OnTurnStart;
    [FoldoutGroup("事件")] public UnityEvent OnTurnEnd;

    /// <summary>初始化我方棋子及聚能资源；读取档案动力脊等级，序章/教学按明确关卡配置使用基础数值。</summary>
    public virtual void Init()
    {
        OnInit.Invoke();
        powerSpineLevel = BattleBurstProgression.Initialize(burstGauge, GM.Ins?.PLAYERPROFILE?.powerSpineProgress,
            gameObject.scene.name, burstStageKind, forceDefaultBurstCapacity);
        UpdateBurstBar(true);
        foreach (var piece in pieces)
        {
            if (piece == null) continue;
            piece.Init(this, BattleScene.Ins.BM.pieceDataListSO.GetPieceData(piece.pieceID));
        }

        // 敌方也复用本入口，场景名单可能含空位。
        var firstPlayer = pieces.Find(piece => piece != null && piece.isPlayerPiece);
        if (firstPlayer != null) BattleScene.Ins.UM.pieceInfoPanel.OnSelectPiece(firstPlayer);
        BattleScene.Ins.UM.ShowBurstReady(false);
    }

    /// <summary>兼容序列化回合事件，仅为当前行动的我方棋子开启操作。</summary>
    public virtual void TurnStart()
    {
        var piece = BattleScene.Ins.BM.ActivePiece;
        if (piece != null && pieces.Contains(piece)) BeginPieceTurn(piece);
    }

    /// <summary>开启一名我方棋子的普通回合输入与 UI；棋子和 Buff 的回合结算由调度器负责。</summary>
    public void BeginPieceTurn(PieceController piece)
    {
        isInTurn = true;
        OnTurnStart?.Invoke();
        BattleScene.Ins.UM.pieceInfoPanel.OnSelectPiece(piece);
        BattleScene.Ins.UM.OnTurnStart();
    }

    /// <summary>兼容序列化回合结束事件，转交个人回合结束处理。</summary>
    public virtual void TurnEnd() => EndPieceTurn();

    /// <summary>关闭我方普通回合输入并发送结束事件，不结束聚能或批量结算队友。</summary>
    public void EndPieceTurn()
    {
        isInTurn = false;
        OnTurnEnd?.Invoke();

    }

    /// <summary>增加基础聚能量并刷新 UI；聚能中不自充能，首次达到可发动条件时提示。</summary>
    public void ChargeBurst(float amount)
    {
        if (isBursting) return;
        bool wasReady = ableBurst;
        burstGauge.Add(amount);
        if (!wasReady && ableBurst)
        {
            GM.Ins.AM.PlayAudio(AudioCueType.ChargeFull);
            if (BattleScene.Ins.BM.Training == null) BattleScene.Ins.BM.battleDialogueManager.TriggerBurstReady();
        }
        RefreshBurstUI();
        BattleScene.Ins.BM.Training?.OnBurstChargeChanged();
    }

    /// <summary>按有效参战人数校验后统一支付50；人数不提高费用，失败时不扣费。</summary>
    public bool SpendBurst(int actors)
    {
        if (isBursting || !burstGauge.Spend(actors)) return false;
        RefreshBurstUI();
        return true;
    }

    /// <summary>由调度器在可计入冷却的普通回合结束时调用，推进冷却并刷新 UI。</summary>
    public void CompleteNormalTurnForBurst()
    {
        burstGauge.CompleteNormalTurn();
        RefreshBurstUI();
    }

    /// <summary>开启聚能并冻结本场引信/爆炸物；统一支付、全体额外AP和自由交接由调度器负责。</summary>
    public void EnterBurstMode()
    {
        isBursting = true;
        BattleScene.Ins.BM.FreezeBurstWorld(this);
        totalDamage = 0;
        burstTarget = null;
        BattleScene.Ins.BM.ShowBurstGray(true);
        BattleScene.Ins.UM.ShowBurstNotice(true);
        GM.Ins.AM.PlayAudio(AudioCueType.ChargeStart);
        RefreshBurstUI();
    }

    /// <summary>退出聚能、开始冷却并启动延期释放；调度器须等待释放结束后恢复控制，保留未花费能量。</summary>
    public void EndBurstMode()
    {
        if (!isBursting) return;
        isBursting = false;
        burstGauge.BeginCooldown();
        totalDamage = 0;
        burstTarget = null;
        BattleScene.Ins.BM.ShowBurstGray(false);
        BattleScene.Ins.UM.ShowBurstNotice(false);
        GM.Ins.AM.PlayAudio(AudioCueType.ChargeExit);
        RefreshBurstUI();
        BattleScene.Ins.BM.ReleaseBurstEffects();
    }

    /// <summary>同步聚能槽、按钮可用状态与等待/退出/冷却文字，不再显示预选人数。</summary>
    public void RefreshBurstUI()
    {
        UpdateBurstBar();
        var battle = BattleScene.Ins.BM;
        var button = BattleScene.Ins.UM.burstButton;
        if (button == null) return;
        button.gameObject.SetActive(true);
        button.interactable = battle.Training?.RestrictsCommands != true && (isBursting || battle.BurstInputPending || (ableBurst && battle.SpeedTurnsActive));
        var label = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
        string amount = $"{burstCharge:0}/{maxBurstCharge:0}";
        if (burstAmount != null) burstAmount.text = amount;
        if (label != null) label.text = isBursting ? "结束聚能" : battle.BurstInputPending
            ? "取消聚能请求" : BurstCooldown > 0
            ? $"聚能冷却 {BurstCooldown}" : $"聚能  {amount}";
        if (centralBurstFill != null)
        {
            centralBurstFill.color = Color.white;
            if (button.interactable && !battle.BurstInputPending && burstCharge >= maxBurstCharge && maxBurstCharge > 0)
                centralBurstFill.DOFade(.65f, .85f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine)
                    .SetLink(centralBurstFill.gameObject);
        }
    }

    /// <summary>保留旧按钮序列化入口；速度模式自动交棒，此入口不执行操作。</summary>
    public void OnClickTurnEnd() { }
    /// <summary>将聚能按钮事件转交战斗调度器处理。</summary>
    public void OnClickBurst() => BattleScene.Ins.BM.OnBurstButton();

    private void UpdateBurstBar(bool instant = false)
    {
        float ratio = maxBurstCharge > 0 ? Mathf.Clamp01(burstCharge / maxBurstCharge) : 0f;
        RefreshFill(burstChargeBarFill);
        RefreshFill(centralBurstFill);

        // 两处使用同一份充能进度，连续命中时取消上一段动画。
        void RefreshFill(Image fill)
        {
            if (fill == null) return;
            fill.DOKill();
            if (instant) fill.fillAmount = ratio;
            else fill.DOFillAmount(ratio, 0.3f).SetDelay(0.3f);
        }
    }

    public int AddBurstDamage(PieceController enemy, int damage)
    {
        return BattleScene.Ins.BM.damageManager.AddBurstDamage(enemy, damage);
    }
}
