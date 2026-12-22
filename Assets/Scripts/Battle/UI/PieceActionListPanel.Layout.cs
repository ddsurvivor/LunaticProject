using UnityEngine;

public partial class PieceActionListPanel
{
    [SerializeField] private Sprite menuRowFill;
    [SerializeField] private Sprite menuRowOutline;
    [SerializeField, Min(0.01f)] private float rowRevealDuration = 0.2f;
    [SerializeField, Min(0)] private float maximumRowInterval = 0.2f;
    [SerializeField, Min(0.01f)] private float maximumRevealTime = 0.8f;
    private bool menuReady;
    private RectTransform primaryRoot, primaryContent, secondaryRoot, secondaryContent;
    private UnityEngine.UI.ScrollRect primaryScroll, secondaryScroll;
    private UnityEngine.UI.Text emptyLabel;
    private Canvas menuCanvas;
    private const float RowWidth = 230f;
    private const float ButtonHeight = 44f;
    private float RowSpacing => Mathf.Max(6, Mathf.Ceil(ButtonHeight * (actionButtonPrefab.HoverScaleMultiplier - 1)) + 2);
    private float RowHeight => ButtonHeight + RowSpacing;
    private float RightPadding => Mathf.Ceil(RowWidth * (actionButtonPrefab.HoverScaleMultiplier - 1)) + 16;
    private float VerticalPadding => Mathf.Max(4, Mathf.Ceil(ButtonHeight * (actionButtonPrefab.HoverScaleMultiplier - 1) / 2) + 2);
    private float HorizontalPadding => RightPadding + 4;
    private const float MenuGap = 8f;
    private const float SafeMargin = 24f; // Canvas 单位，叠加设备安全区。

    private void BuildMenuLayout()
    {
        menuCanvas = GetComponentInParent<Canvas>().rootCanvas;
        var root = (RectTransform)transform;
        foreach (Transform child in root) child.gameObject.SetActive(false);
        root.localScale = Vector3.one;
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0, 1);
        var prefab = Resources.Load<UnityEngine.UI.ScrollRect>("UI/BattleActionMenu");
        if (prefab == null)
        {
            Debug.LogError("缺少战斗行动菜单预制体", this);
            gameObject.SetActive(false);
            return;
        }
        primaryScroll = BindScroll(prefab, "ActionViewport");
        secondaryScroll = BindScroll(prefab, "SecondaryViewport");
        primaryRoot = (RectTransform)primaryScroll.transform;
        secondaryRoot = (RectTransform)secondaryScroll.transform;
        primaryContent = primaryScroll.content;
        secondaryContent = secondaryScroll.content;
        skillListPanel = secondaryRoot.gameObject;
        emptyLabel = secondaryContent.GetComponentInChildren<UnityEngine.UI.Text>(true);
        secondaryRoot.gameObject.SetActive(false);
        menuReady = true;
        gameObject.SetActive(false);
    }

    private UnityEngine.UI.ScrollRect BindScroll(UnityEngine.UI.ScrollRect prefab, string title)
    {
        var scroll = Instantiate(prefab, transform, false);
        scroll.name = title;
        var group = scroll.content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
        // 为相邻按钮同时缩放的过渡帧留间距，并在裁剪区域内预留放大余量。
        group.spacing = RowSpacing;
        group.padding = new RectOffset(4, Mathf.CeilToInt(RightPadding), Mathf.CeilToInt(VerticalPadding), Mathf.CeilToInt(VerticalPadding));
        scroll.scrollSensitivity = RowHeight;
        return scroll;
    }

    private void RevealRows(System.Collections.Generic.List<ActionBtn> rows)
    {
        int count = 0;
        foreach (var row in rows) if (row.gameObject.activeSelf) count++;
        float duration = Mathf.Min(rowRevealDuration, maximumRevealTime);
        float interval = ActionMenuTiming.Interval(count, duration, maximumRowInterval, maximumRevealTime);
        int index = 0;
        foreach (var row in rows)
            if (row.gameObject.activeSelf) row.Reveal(index++ * interval, duration);
    }

    private void LateUpdate()
    {
        if (!menuReady || pc == null) return;
        if (!CanAct()) { HidePanel(); return; }
        foreach (var row in primaryRows) if (row.gameObject.activeSelf) row.Refresh();
        foreach (var row in secondaryRows) if (row.gameObject.activeSelf) row.Refresh();
        RefreshHover();
        RefreshDetails();
        emptyLabel.text = ActionTypeLabels.English ? "No available entries" : "暂无可用条目";
        RefreshMenuLayout(false);
    }

    private void RefreshMenuLayout(bool resetScroll)
    {
        if (!menuReady || pc == null || Camera.main == null) return;
        var root = (RectTransform)transform;
        var parent = (RectTransform)root.parent;
        var camera = menuCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : menuCanvas.worldCamera;
        var area = BattleScene.Ins.UM.GetActionPanelArea(parent, camera, SafeMargin);
        var min = area.min;
        var max = area.max;
        float availableHeight = Mathf.Max(RowHeight, max.y - min.y);
        float width = Mathf.Max(80 + HorizontalPadding, Mathf.Min(RowWidth + HorizontalPadding, (max.x - min.x - MenuGap) / 2));
        float height = Mathf.Min(availableHeight, primaryEntries.Count * RowHeight - RowSpacing + 2 * VerticalPadding);
        float secondHeight = Mathf.Min(availableHeight, Mathf.Max(1, secondaryEntries.Count) * RowHeight - RowSpacing + 2 * VerticalPadding);
        Place(primaryRoot, Vector2.zero, new Vector2(width, height));
        root.sizeDelta = primaryRoot.sizeDelta;
        Place(secondaryRoot, Vector2.zero, new Vector2(width, secondHeight));
        if (resetScroll)
        {
            primaryScroll.StopMovement();
            secondaryScroll.StopMovement();
            secondaryScroll.verticalNormalizedPosition = 1;
            if (expandedRow == null) primaryScroll.verticalNormalizedPosition = 1;
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(primaryContent);
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(secondaryContent);
        }
        bool expanded = expandedRow != null && skillListPanel.activeSelf;
        float secondTop = 0;
        if (expanded)
        {
            var trigger = (RectTransform)expandedRow.transform;
            float center = root.InverseTransformPoint(trigger.TransformPoint(trigger.rect.center)).y;
            // 先保持可见面板中心与触发行中心一致，超出整组可容纳范围时再约束。
            secondTop = Mathf.Clamp(center + secondHeight / 2,
                secondHeight - availableHeight, availableHeight - height);
        }
        float localTop = expanded ? Mathf.Max(0, secondTop) : 0;
        float localBottom = expanded ? Mathf.Min(-height, secondTop - secondHeight) : -height;
        var screen = Camera.main.WorldToScreenPoint(pc.transform.position);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, camera, out var point);
        float totalWidth = expanded ? width * 2 + MenuGap : width;
        bool flip = point.x + 36 + totalWidth > max.x;
        float x = flip ? point.x - 36 - totalWidth : point.x + 36;
        x = Mathf.Clamp(x, min.x, Mathf.Max(min.x, max.x - totalWidth));
        float y = Mathf.Clamp(point.y + 80, min.y - localBottom, max.y - localTop);
        root.localPosition = new Vector3(x + (flip && expanded ? width + MenuGap : 0), y, 0);
        secondaryRoot.anchoredPosition = new Vector2(flip ? -width - MenuGap : width + MenuGap, secondTop);
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
