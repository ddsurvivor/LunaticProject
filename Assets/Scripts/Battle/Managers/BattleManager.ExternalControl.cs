using System;
using UnityEngine;

public enum BattleOutcome { None, PlayerVictory, PlayerDefeat }

/// <summary>当前战斗流程的只读副本；外部观察者修改它不会改变战斗状态。</summary>
public sealed class BattleFlowSnapshot
{
    public string ScenePath { get; internal set; }
    public int Attempt { get; internal set; }
    public BattleManager.StartupPhase Startup { get; internal set; }
    public SpaceStationTrainingController.TrainingStep? TrainingStep { get; internal set; }
    public int TrainingRevision { get; internal set; }
    public string TrainingReason { get; internal set; }
    public int PendingWave { get; internal set; }
    public int SecondWaveActivations { get; internal set; }
    public int ThirdWaveActivations { get; internal set; }
    public bool ReaderVisible { get; internal set; }
    public string StoryName { get; internal set; }
    public int NextStoryLineIndex { get; internal set; }
    public bool WaitingForChoice { get; internal set; }
    public bool Paused { get; internal set; }
    public bool Moving { get; internal set; }
    public bool PresentingAction { get; internal set; }
    public int ActivePieceInstanceId { get; internal set; }
    public BattleOutcome Outcome { get; internal set; }
    public bool ResultVisible { get; internal set; }
    public bool RewardsCommitted { get; internal set; }
    public int RewardCommitCount { get; internal set; }
    public bool LeavingBattle { get; internal set; }
    public string TutorialId { get; internal set; }
    public bool TutorialPageReady { get; internal set; }
    public bool TutorialTransient { get; internal set; }
    public string[] PauseOwners { get; internal set; }
    public int StoryRunVersion { get; internal set; }
    public int PresentedStoryLine { get; internal set; }
    public bool StoryTyping { get; internal set; }
    public bool TutorialVisible { get; internal set; }
    public int TutorialVersion { get; internal set; }
    public int TutorialPage { get; internal set; }
    public int TutorialPageCount { get; internal set; }
    public bool PendingReactions { get; internal set; }
    public int PendingBurstEvents { get; internal set; }
}

public partial class BattleManager
{
    private UnityEngine.Object externalControlOwner; // 同一场战斗只允许一个外部控制器接管玩家。
    private bool isolateExternalResults;
    /// <summary>外部控制器持有玩家输入时，鼠标输入入口应让出控制权。</summary>
    public bool HasExternalPlayerControl => externalControlOwner != null;
    /// <summary>核对完整流程控制器的输入所有权；非持有者不能借装配入口修改战斗。</summary>
    public bool IsPlayerControlOwner(UnityEngine.Object owner) => owner != null && externalControlOwner == owner;
    /// <summary>隔离外部运行的交互展示、保存和胜负副作用，不影响战斗规则。</summary>
    public bool SuppressExternalPresentation => HasExternalPlayerControl && isolateExternalResults;
    /// <summary>战斗是否仍处于生命周期中，包含部署和开战等待阶段。</summary>
    public bool IsBattleRunning => inBattle;
    /// <summary>读取正式胜负结算结果；未结束或重新初始化后的战斗为 None。</summary>
    public BattleOutcome LastOutcome { get; private set; }
    /// <summary>正式胜负判定时触发一次；隔离模式会先停止调度再发送通知。</summary>
    public event Action<BattleOutcome> BattleCompleted;

    /// <summary>采集独立于操作命令的流程状态；返回值不持有可变战斗对象引用。</summary>
    public BattleFlowSnapshot CaptureFlowSnapshot()
    {
        var scene = BattleScene.Ins;
        var reader = scene != null && scene.BM == this ? scene.UM?.logSystem : null;
        var training = Training;
        var tutorial = tutorialManager?.tutorialPanel;
        bool tutorialVisible = tutorial != null && tutorial.isActiveAndEnabled;
        return new BattleFlowSnapshot
        {
            ScenePath = gameObject.scene.path,
            Attempt = GM.Ins != null ? GM.Ins.BattleAttempt : 0,
            Startup = startupPhase,
            TrainingStep = training != null ? training.Step : (SpaceStationTrainingController.TrainingStep?)null,
            TrainingRevision = training != null ? training.StepRevision : 0,
            TrainingReason = training != null ? training.LastStepReason : null,
            PendingWave = training != null ? training.PendingWave : 0,
            SecondWaveActivations = training != null ? training.SecondWaveActivations : 0,
            ThirdWaveActivations = training != null ? training.ThirdWaveActivations : 0,
            ReaderVisible = reader != null && reader.gameObject.activeInHierarchy,
            StoryName = reader != null ? reader.CurrentStoryName : null,
            NextStoryLineIndex = reader != null ? reader.NextStoryLineIndex : 0,
            WaitingForChoice = reader != null && reader.IsWaitingForChoice,
            Paused = scene != null && scene.BM == this && scene.TM != null && scene.TM.IsPaused,
            Moving = moveManager != null && moveManager.IsMoving,
            PresentingAction = startupInitialized && HasCombatPresentation,
            ActivePieceInstanceId = ActivePiece != null ? ActivePiece.GetInstanceID() : 0,
            Outcome = LastOutcome,
            ResultVisible = scene != null && scene.BM == this && scene.UM != null && scene.UM.IsResultVisible,
            RewardsCommitted = rewardsCommitted,
            RewardCommitCount = RewardCommitCount,
            LeavingBattle = leavingBattle,
            PauseOwners = scene != null && scene.BM == this && scene.TM != null ? scene.TM.CapturePauseOwners() : Array.Empty<string>(),
            StoryRunVersion = reader != null ? reader.StoryRunVersion : 0,
            PresentedStoryLine = reader != null ? reader.PresentedLineIndex : -1,
            StoryTyping = reader != null && reader.IsTextTyping,
            TutorialVisible = tutorialVisible,
            TutorialId = tutorialVisible ? tutorial.TutorialId : null,
            TutorialTransient = tutorialVisible && tutorial.IsTransient,
            TutorialPageReady = tutorialVisible && tutorial.IsPageReady,
            TutorialVersion = tutorial != null ? tutorial.PresentationVersion : 0,
            TutorialPage = tutorial != null ? tutorial.CurrentPageIndex : -1,
            TutorialPageCount = tutorial != null ? tutorial.PageCount : 0,
            PendingReactions = HasPendingBattleReactions || HasPendingRecognitionSettlement,
            PendingBurstEvents = this.PendingBurstEvents
        };
    }

    /// <summary>独占接管程序化玩家输入；完整流程仅允许初始化前已隔离的临时战斗会话。</summary>
    public bool TryAcquirePlayerControl(UnityEngine.Object owner, bool isolateResults = true)
    {
        if (owner == null || LastOutcome != BattleOutcome.None || externalControlOwner != null && externalControlOwner != owner) return false;
        // 完整流程保留剧情和结算，必须在战斗初始化前就安装禁写档案副本。
        if (!isolateResults && (GM.Ins == null || !GM.Ins.IsTransientBattleSession)) return false;
        externalControlOwner = owner;
        isolateExternalResults = isolateResults;
        BattleScene.Ins?.CM?.ClearEnemyTargetLineInteraction();
        return true;
    }

    /// <summary>只有持有者可释放输入，禁用或销毁控制器时应调用；不取消已经启动的动作。</summary>
    public void ReleasePlayerControl(UnityEngine.Object owner)
    {
        if (externalControlOwner != owner) return;
        externalControlOwner = null;
        isolateExternalResults = false;
    }

    /// <summary>程序化命令仍须经过正常回合、费用、导航与目标校验，不能操作敌方或非当前棋子。</summary>
    public BattleCommandResult TryIssuePlayerCommand(UnityEngine.Object owner, PieceController actor, PlayerBattleCommand command)
    {
        if (externalControlOwner == null || externalControlOwner != owner || actor == null ||
            !actor.isPlayerPiece || !PlayerController.pieces.Contains(actor) || !CanControlPiece(actor)) return BattleCommandResult.Rejected;
        return actor.ExecutePlayerCommand(command);
    }

    private bool ObserveBattleOutcome(BattleOutcome outcome)
    {
        if (LastOutcome != BattleOutcome.None) return true;
        if (DeferBurstOutcome(outcome)) return true;
        BattleScene.Ins.TM.SetFastForward(false);
        CancelBattleReactions();
        _timedMemeStatuses?.ClearAll();
        ClearNetworkConnections();
        bool intercept = SuppressExternalPresentation; // 回调可能释放持有权，先快照是否拦截结算副作用。
        if (intercept)
        {
            CancelBattleStartup();
            inBattle = false;
            AIController.isInTurn = false;
        }
        if (LastOutcome == BattleOutcome.None)
        {
            LastOutcome = outcome;
            BattleCompleted?.Invoke(outcome);
        }
        return intercept;
    }
}
