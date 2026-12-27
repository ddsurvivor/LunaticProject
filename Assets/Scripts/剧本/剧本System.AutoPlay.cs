using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using OfficeOpenXml;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;
using DG.Tweening;
using Sirenix.OdinInspector;
using Sirenix.Utilities;

public partial class 剧本System
{
    // ===== 自动播放系统 ====== //
    private bool isAutoPlay = false; // 玩家选择的自动模式，不因等待选项或关闭面板而清除
    private bool isFastForward = false;
    private bool isWaitingForChoice = false;
    private float autoPlayElapsed;
    private 打字机 currentTypewriter;
    public bool IsAutoPlay => isAutoPlay;
    public bool IsFastForward => isFastForward;
    public bool IsWaitingForChoice => isWaitingForChoice;
    /// <summary>当前正文仍在逐字呈现；观察者应等待结束后再按正常入口推进。</summary>
    public bool IsTextTyping => currentTypewriter != null && currentTypewriter.IsTyping;

    [Header("自动播放")] [Tooltip("自动按钮；留空时查找子物体中已绑定 ToggleAutoPlay 的按钮")] [SerializeField]
    private CustomAdvancedButton autoPlayButton;

    [Tooltip("快进按钮；留空时查找子物体中已绑定 ToggleFastForward 的按钮")] [SerializeField]
    private CustomAdvancedButton fastForwardButton;

    [SerializeField] private float normalDelay = 3.0f;
    [SerializeField] private float fastForwardDelay = 0.3f;

    /// <summary>切换自动播放。开启时立即推进一句。</summary>
    public void ToggleAutoPlay()
    {
        if (WaitingForGift || HistoryOpen || IsReaderHiding) return;
        isAutoPlay = !isAutoPlay;
        autoPlayElapsed = 0f;
        SyncPlaybackButtons();
        Debug.Log(isAutoPlay ? "【剧情系统】已开启自动播放" : "【剧情系统】已关闭自动播放");
        // 开启时立即推进一次；后续正文仍等待自然显示完成和设置中的间隔。
        if (isAutoPlay) Next();
    }

    /// <summary>切换快进，仅在自动播放开启时生效。</summary>
    public void ToggleFastForward()
    {
        if (HistoryOpen || IsReaderHiding || !isAutoPlay) return;
        isFastForward = !isFastForward;
        autoPlayElapsed = 0f;
        SyncPlaybackButtons();
        Debug.Log($"【剧情系统】快进状态: {isFastForward}");
    }

    /// <summary>玩家主动关闭自动模式，同时同步按钮状态。</summary>
    public void StopAutoPlay()
    {
        isAutoPlay = false;
        autoPlayElapsed = 0f;
        SyncPlaybackButtons();
    }

    /// <summary>同步自动和快进按钮的选中状态与可点击状态。</summary>
    private void SyncPlaybackButtons()
    {
        if (!isAutoPlay) isFastForward = false;
        SyncPlaybackButton(ref autoPlayButton, nameof(ToggleAutoPlay), isAutoPlay);
        SyncPlaybackButton(ref fastForwardButton, nameof(ToggleFastForward), isFastForward);
        if (fastForwardButton != null)
        {
            fastForwardButton.SetInteractable(isAutoPlay);
            if (fastForwardButton.TryGetComponent<Button>(out var uiButton))
                uiButton.interactable = isAutoPlay;
        }
    }

    private void SyncPlaybackButton(ref CustomAdvancedButton target, string methodName, bool isOn)
    {
        if (target == null)
        {
            foreach (var button in GetComponentsInChildren<CustomAdvancedButton>(true))
            {
                if (CallsPlaybackMethod(button.onClickEvent, methodName) ||
                    (button.TryGetComponent<UnityEngine.UI.Button>(out var uiButton) &&
                     CallsPlaybackMethod(uiButton.onClick, methodName)))
                {
                    target = button;
                    break;
                }
            }
        }

        if (target != null)
        {
            target.SetToggleMode(true);
            target.SetIsOn(isOn);
        }
    }

    private bool CallsPlaybackMethod(UnityEngine.Events.UnityEvent clickEvent, string methodName)
    {
        if (clickEvent == null) return false;
        for (int i = 0; i < clickEvent.GetPersistentEventCount(); i++)
        {
            if (clickEvent.GetPersistentTarget(i) == this &&
                clickEvent.GetPersistentMethodName(i) == methodName)
                return true;
        }

        return false;
    }

    private void Update()
    {
        if (WaitingForGift || HistoryOpen || IsReaderHiding) return;
        if (UpdateReaderInput()) return;

        // 使用随组件启停的计时，避免面板隐藏后残留已被 Unity 停止的协程引用。
        if (!isAutoPlay || isWaitingForChoice || 已储存剧本 == null || 已阅读 >= 已储存剧本.Length)
        {
            autoPlayElapsed = 0f;
            return;
        }

        // 普通自动播放只在当前正文逐字显示完成后开始等待；快进不等打字机。
        if (!isFastForward && currentTypewriter != null && currentTypewriter.IsTyping)
        {
            autoPlayElapsed = 0f;
            return;
        }
        var settings = GM.Ins != null && GM.Ins.DM != null ? GM.Ins.DM.settingsData : null;
        float delay = isFastForward
            ? Mathf.Max(0.1f, settings != null ? settings.fastForwardInterval : fastForwardDelay)
            : Mathf.Max(0f, settings != null ? settings.autoPlayDelay : normalDelay);
        autoPlayElapsed += UseUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        if (autoPlayElapsed >= delay)
        {
            autoPlayElapsed = 0f;
            Next();
        }
    }
    private void OnEnable()
    {
        readerAudioStopped = false;
        RestoreReaderVisibility();
        autoPlayElapsed = 0f;
        SyncPlaybackButtons();
    }

    private void OnDisable()
    {
        if (historyPanel != null) historyPanel.Close();
        CancelReaderHide();
        StopReaderShake();
        // 隐藏剧情只暂停推进；玩家选择的自动和快进模式保留到下一段剧本。
        autoPlayElapsed = 0f;
        StopReaderAudio();
    }
}
