using UnityEngine;

public partial class PieceActionListPanel
{
    [SerializeField] private Sprite menuRowFill;
    [SerializeField] private Sprite menuRowOutline;
    [SerializeField, Min(0.01f)] private float rowRevealDuration = 0.2f;
    [SerializeField, Min(0)] private float maximumRowInterval = 0.2f;
    [SerializeField, Min(0.01f)] private float maximumRevealTime = 0.8f;
    private bool menuReady;
    private RectTransform primaryRoot, primaryContent, secondaryContent;
    private UnityEngine.UI.ScrollRect primaryScroll;
    private UnityEngine.UI.Text emptyLabel;
    private Canvas menuCanvas;
    private const float MenuWidth = 278f;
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
        primaryScroll = Instantiate(prefab, transform, false);
        primaryRoot = (RectTransform)primaryScroll.transform;
        primaryContent = primaryScroll.content;
        secondaryContent = (RectTransform)primaryContent.Find("Submenu");
        skillListPanel = secondaryContent.gameObject;
        emptyLabel = secondaryContent.GetComponentInChildren<UnityEngine.UI.Text>(true);
        skillListPanel.SetActive(false);
        menuReady = true;
        gameObject.SetActive(false);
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
        // 面板保持打开时跨越入口边界或切换楼梯，重新绑定行及点击目标。
        if (!ReferenceEquals(menuLadder, FindPlayerLadder()))
        {
            ClearHover();
            BuildActions();
        }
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
        // 二级条目和主行动共用滚动区，展开后只移动分类下方的行。
        float width = Mathf.Clamp(area.width, 1f, MenuWidth);
        if (resetScroll)
        {
            primaryScroll.StopMovement();
            primaryRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(primaryContent);
        }
        float height = Mathf.Min(area.height, primaryContent.rect.height);
        Place(primaryRoot, Vector2.zero, new Vector2(width, height));
        root.sizeDelta = primaryRoot.sizeDelta;
        if (resetScroll)
        {
            float offset = 0;
            if (expandedRow != null)
            {
                var trigger = (RectTransform)expandedRow.transform;
                float top = -trigger.anchoredPosition.y - trigger.rect.height * (1 - trigger.pivot.y);
                offset = Mathf.Clamp(top - 6, 0, primaryContent.rect.height - height);
            }
            primaryContent.anchoredPosition = new Vector2(0, offset);
        }
        var screen = Camera.main.WorldToScreenPoint(pc.transform.position);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, camera, out var point);
        float x = point.x + 46 + width > max.x ? point.x - 46 - width : point.x + 46;
        x = Mathf.Clamp(x, min.x, max.x - width);
        float y = Mathf.Clamp(point.y + 80, min.y + height, max.y);
        root.localPosition = new Vector3(x, y, 0);
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
