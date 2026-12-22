using System.Collections.Generic;
using UnityEngine;

public partial class UIManager
{
    private readonly Dictionary<Transform, Vector3> openingHudScales = new();
    private bool openingDialogueHudHidden; // 从场景启用到开场剧情关闭，不影响战中剧情或其他暂停来源。
    private readonly Dictionary<CanvasGroup, (float alpha, bool interactable, bool blocks, bool enabled)> openingHudGroups = new(); // 首次遮罩前的状态，重复刷新不覆盖。

    /// <summary>战前至开场剧情关闭前遮住战斗Canvas界面并保留原状态；阅读器、骰子和设置仍可使用。</summary>
    public void SetOpeningDialogueHudHidden(bool hidden)
    {
        openingDialogueHudHidden = hidden;
        if (hidden) RefreshOpeningDialogueHud();
        else
        {
            foreach (var item in openingHudGroups)
            {
                if (item.Key == null) continue;
                item.Key.alpha = item.Value.alpha;
                item.Key.interactable = item.Value.interactable;
                item.Key.blocksRaycasts = item.Value.blocks;
                item.Key.enabled = item.Value.enabled;
            }
            openingHudGroups.Clear();
            foreach (var item in openingHudScales)
                if (item.Key != null) item.Key.localScale = item.Value;
            openingHudScales.Clear();
        }
    }

    private void RefreshOpeningDialogueHud()
    {
        if (!openingDialogueHudHidden) return;
        var canvas = pieceInfoPanel != null ? pieceInfoPanel.GetComponentInParent<Canvas>()?.rootCanvas : null;
        if (canvas == null) return;
        var battle = BattleScene.Ins != null ? BattleScene.Ins.BM : null;
        // 按Canvas直系界面遮蔽，覆盖场景直放及运行时新增的聚能条、左下角和消息层。
        foreach (Transform child in canvas.transform)
        {
            if ((logSystem != null && logSystem.transform.IsChildOf(child)) ||
                (checkDicePanel != null && checkDicePanel.transform.IsChildOf(child)) ||
                child.GetComponentInChildren<SettingPanel>(true) != null ||
                ((battle == null || !battle.IsPlayingOpeningDialogue) &&
                 ((skipButton != null && skipButton.transform.IsChildOf(child)) ||
                  child.GetComponentInChildren<TutorialUI>(true) != null))) continue;
            HideOpeningHudRoot(child);
        }
    }

    private void HideOpeningHudRoot(Transform root)
    {
        if (root == null || logSystem != null && logSystem.transform.IsChildOf(root)) return;
        // 场景附加的未分组界面也要遮蔽，保留原缩放，不临时补建组件。
        if (root.GetComponent<CanvasGroup>() == null && root.localScale != Vector3.zero)
        {
            openingHudScales[root] = root.localScale;
            root.localScale = Vector3.zero;
        }
        // 子级可能忽略父CanvasGroup，逐一遮蔽，且保留其原有透明度与射线状态。
        foreach (var group in root.GetComponentsInChildren<CanvasGroup>(true))
        {
            if (!openingHudGroups.ContainsKey(group))
                openingHudGroups.Add(group, (group.alpha, group.interactable, group.blocksRaycasts, group.enabled));
            group.enabled = true;
            group.alpha = 0f;
            group.interactable = group.blocksRaycasts = false;
        }
    }

    // 先于所有Start和首帧绘制遮住场景预置HUD，避免剧情开始前闪现。
    private void Awake() => SetOpeningDialogueHudHidden(true);

    private void OnEnable()
    {
        Canvas.willRenderCanvases += RefreshOpeningDialogueHud;
        var scene = BattleScene.Ins;
        if (scene != null && scene.UM == this && scene.BM != null)
            SetOpeningDialogueHudHidden(scene.BM.IsBeforeBattleStart);
    }
}
