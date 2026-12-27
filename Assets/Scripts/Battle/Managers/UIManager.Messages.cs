using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

public partial class UIManager
{
    private readonly Queue<string> notices = new Queue<string>();
    private float noticeRemaining; // 当前提示剩余的真实秒数，暂停时不递减。
    private Canvas messageCanvas;
    public int PendingNoticeCount => notices.Count;
    public RectTransform NoticeRect => skillNameDisplay;
    public RectTransform NotificationRect => notificationManager != null ? notificationManager.container as RectTransform : null;

    private void InitializeMessageLanes()
    {
        messageCanvas = pieceInfoPanel.GetComponentInParent<Canvas>().rootCanvas;
        if (skillNameDisplay != null)
        {
            skillNameDisplay.SetParent(messageCanvas.transform, false);
            PlaceMessageRect(skillNameDisplay, new Vector2(.5f, 1), new Vector2(0, -270), new Vector2(500, 64));
            skillNameDisplay.gameObject.SetActive(false);
        }
        if (NotificationRect != null)
        {
            NotificationRect.SetParent(messageCanvas.transform, false);
            PlaceMessageRect(NotificationRect, Vector2.one, new Vector2(-18, -280), new Vector2(340, 280));
        }
        if (logPanel != null)
        {
            var rect = logPanel.transform as RectTransform;
            rect.SetParent(messageCanvas.transform, false);
            PlaceMessageRect(rect, new Vector2(1, 0), new Vector2(-32, 196), new Vector2(280, 34));
            logPanel.EnsureScrolling();
            PositionLogActions(rect);
            logPanel.ClearLog();
        }
    }

    private void PositionLogActions(RectTransform log)
    {
        // 标题底边固定在距屏底 196 处。两个操作中心分别距屏底 70、150，正文只向上增高。
        if (burstButton != null && burstButton.transform is RectTransform button)
        {
            var gauge = BattleScene.Ins.BM.PlayerController.BurstGauge;
            var burst = gauge != null && button.parent == gauge && gauge != messageCanvas.transform ? gauge : button;
            burst.SetParent(log, false);
            burst.anchorMin = burst.anchorMax = new Vector2(.5f, 0f);
            // 现由战报的 CanvasGroup 遮蔽，开场结束时不再还原旧的独立缩放。
            openingHudScales.Remove(burst);
            var image = burstButton.targetGraphic;
            float width = button.rect.width; // 去掉切片两侧不可点击的透明边缘。
            if (image != null) width -= image.raycastPadding.x + image.raycastPadding.z;
            burst.localScale = Vector3.one * (log.rect.width / Mathf.Max(1f, width));
            float offset = burst == button ? 0f : button.anchoredPosition.y * burst.localScale.y;
            burst.anchoredPosition = new Vector2(0f, -126f - offset);
        }
        if (undoMoveBtn is RectTransform undo)
        {
            undo.SetParent(log, false);
            undo.anchorMin = undo.anchorMax = new Vector2(1f, 0f);
            undo.anchoredPosition = new Vector2(-90f, -46f);
            openingHudScales.Remove(undo);
            undo.localScale = new Vector3(.265f, .25f, 1f);
            undoButton = undo.GetComponent<CustomAdvancedButton>();
            undoLabel = undo.GetComponentInChildren<UnityEngine.UI.Text>(true);
            if (undoLabel != null)
            {
                undoLabel.fontSize = 82;
                undoLabel.rectTransform.sizeDelta = new Vector2(640f, 176f);
                undoLabel.rectTransform.anchoredPosition = new Vector2(0f, 25f);
                undoLabel.text = undoLabel.font.HasCharacter('↶') ? "↶  撤销移动" : "←  撤销移动";
            }
            ShowUndoMoveButton(false);
        }
    }

    private static void PlaceMessageRect(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.localScale = Vector3.one; rect.localRotation = Quaternion.identity;
        rect.sizeDelta = size; rect.anchoredPosition = position;
    }

    /// <summary>临时提示写入现有有界日志并按顺序显示；待播最多32条，超限丢弃最旧提示。</summary>
    public void EnqueueNotice(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || IsResultVisible) return;
        logPanel?.PlayerLog(message);
        if (notices.Count >= 32) notices.Dequeue();
        notices.Enqueue(message);
    }

    /// <summary>播放聚能发动或解除的逐帧动画，保留消息队列和战报，不拦截操作。</summary>
    public void ShowBurstNotice(bool entering)
    {
        // 连续切换时先取消旧淡出，避免上一次回调关闭新动画。
        foreach (var flash in new[] { burstStart, burstEnd })
            if (flash != null) { flash.DOKill(); flash.gameObject.SetActive(false); }
        if (IsResultVisible) return;

        var image = entering ? burstStart : burstEnd;
        if (image != null && image.TryGetComponent<Animator>(out var animator) && animator.runtimeAnimatorController != null)
        {
            image.raycastTarget = false;
            image.color = Color.white;
            image.gameObject.SetActive(true);
            animator.Play(0, 0, 0f);
            animator.Update(0f);
            float duration = animator.GetCurrentAnimatorStateInfo(0).length; // 与当前片段共用游戏时钟。
            image.DOFade(0f, duration * .2f).SetDelay(duration * .8f)
                .SetEase(Ease.Linear).OnComplete(() => image.gameObject.SetActive(false));
        }
        EnqueueNotice(entering ? "聚能开始" : "聚能结束");
    }

    private void UpdateMessageLanes()
    {
        if (messageCanvas == null) return;
        if (skillNameDisplay != null && !IsResultVisible && !BattleScene.Ins.TM.IsPaused)
        {
            noticeRemaining -= Time.unscaledDeltaTime;
            if (noticeRemaining <= 0)
            {
                if (notices.Count > 0)
                {
                    skillNamText.text = notices.Dequeue();
                    skillNameDisplay.gameObject.SetActive(true);
                    noticeRemaining = 1.2f;
                }
                else skillNameDisplay.gameObject.SetActive(false);
            }
        }
        ClampMessageRect(skillNameDisplay);
        ClampMessageRect(NotificationRect);
        if (logPanel != null) ClampMessageRect(logPanel.transform as RectTransform);
    }

    private void ClampMessageRect(RectTransform rect)
    {
        if (rect == null || !rect.gameObject.activeInHierarchy) return;
        var corners = new Vector3[4]; rect.GetWorldCorners(corners);
        var camera = messageCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : messageCanvas.worldCamera;
        var min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        var max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
        var safe = Screen.safeArea;
        var offset = new Vector2(min.x < safe.xMin ? safe.xMin - min.x : max.x > safe.xMax ? safe.xMax - max.x : 0,
            min.y < safe.yMin ? safe.yMin - min.y : max.y > safe.yMax ? safe.yMax - max.y : 0);
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)messageCanvas.transform,
            min + offset, camera, out var target)) rect.position += target - corners[0];
    }

    /// <summary>取消本场待播提示与旧Tween，避免隐藏窗口或转场后回调复活。</summary>
    public void ClearTransientMessages()
    {
        notices.Clear(); noticeRemaining = 0;
        if (skillNameDisplay != null) { skillNameDisplay.DOKill(); skillNameDisplay.gameObject.SetActive(false); }
        foreach (var image in new[] { burstStart, burstEnd, checkSuccess, checkFail })
            if (image != null) { image.DOKill(); image.gameObject.SetActive(false); }
    }

}
