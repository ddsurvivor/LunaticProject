using UnityEngine;
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine.UI;

/// <summary>
/// 物品标签类型
/// </summary>
public enum ItemTag
{
    [LabelText("全部")]All,        // 全部
    [LabelText("消耗品")]Consumables,// 消耗品
    [LabelText("插件")]Plugins,    // 插件
    [LabelText("材料")]Materials   // 材料（示例扩展）
}
public class BackpackPanel : UIPanel
{
    [SerializeField] private SuppliesPanel suppliesPrefab; // 角色菜单使用新版，战斗快捷背包沿用原布局。
    private SuppliesPanel supplies;

    [Header("背包滚动面板")]
    [SerializeField] private ScrollRect backpackScrollRect;

    [Header("预设的30个格子")]
    [SerializeField] private ItemSlot[] itemSlots = new ItemSlot[30];

    [Header("详情面板引用")]
    [SerializeField] private ItemDetailPanel detailPanel;

    [Header("分类标签按钮")]
    [SerializeField] private Button btnAll;
    [SerializeField] private Button btnConsumables;
    [SerializeField] private Button btnPlugins;

    private ItemTag currentTag = ItemTag.All; // 当前选中的标签

    private void Awake()
    {
        if (suppliesPrefab != null)
        {
            supplies = Instantiate(suppliesPrefab, transform, false);
            return;
        }
        // 初始化所有格子并绑定点击事件
        foreach (var slot in itemSlots)
        {
            slot.Init(OnSlotSelected);
        }

        // 绑定标签按钮事件
        if (btnAll != null) btnAll.onClick.AddListener(() => SwitchTag(ItemTag.All));
        if (btnConsumables != null) btnConsumables.onClick.AddListener(() => SwitchTag(ItemTag.Consumables));
        if (btnPlugins != null) btnPlugins.onClick.AddListener(() => SwitchTag(ItemTag.Plugins));

        ClearAllSlots();
        if (detailPanel != null) detailPanel.Close();
    }

    public void OnEnable()
    {
        gameObject.SetActive(true);
        Refresh();
    }

    public void Close()
    {
        if (detailPanel != null) detailPanel.Close();
        gameObject.SetActive(false);
    }

    /// <summary>
    /// 切换分类标签
    /// </summary>
    public void SwitchTag(ItemTag newTag)
    {
        if (supplies != null) { supplies.SwitchTag(newTag); return; }
        currentTag = newTag;
        if (detailPanel != null) detailPanel.Close(); // 切换标签时关闭详情
        Refresh();
    }

    /// <summary>
    /// 刷新背包（核心过滤逻辑）
    /// </summary>
    public void Refresh()
    {
        if (supplies != null) { supplies.Refresh(); return; }
        // 1. 获取玩家原始背包数据
        List<ItemPack> rawPacks = GM.Ins.PLAYERPROFILE.itemPacks;
        
        // 2. 根据当前选中的 Tag 进行数据筛选
        List<ItemPack> filteredPacks = new List<ItemPack>();

        foreach (var pack in rawPacks)
        {
            if (currentTag == ItemTag.All)
            {
                filteredPacks.Add(pack);
            }
            else
            {
                // 获取配置检查类型是否匹配
                ItemData data = GM.Ins.marketSystem.marketItemListSO.GetData(pack.itemName);
                if (data != null && data.itemTag == currentTag)
                {
                    filteredPacks.Add(pack);
                }
            }
        }

        var profile = GM.Ins.PLAYERPROFILE;
        var plugins = currentTag == ItemTag.All || currentTag == ItemTag.Plugins
            ? ComponentEquipment.InventoryEntries(profile.componentInventory, profile.player)
            : new List<ComponentInventoryEntry>();
        int requiredSlots = filteredPacks.Count + plugins.Count;
        if (requiredSlots > itemSlots.Length && itemSlots.Length > 0)
        {
            var template = itemSlots[0];
            ComponentInventoryUI.EnsureScrollableGrid((RectTransform)template.transform.parent);
            int previousCount = itemSlots.Length;
            System.Array.Resize(ref itemSlots, requiredSlots);
            for (int i = previousCount; i < itemSlots.Length; i++)
            {
                itemSlots[i] = Instantiate(template, template.transform.parent);
                itemSlots[i].Init(OnSlotSelected);
            }
        }

        // 普通物品和插件各自绑定，避免复用格子残留旧详情。
        for (int i = 0; i < itemSlots.Length; i++)
        {
            if (i < filteredPacks.Count)
            {
                itemSlots[i].SetItem(filteredPacks[i]);
            }
            else if (i - filteredPacks.Count < plugins.Count)
            {
                var entry = plugins[i - filteredPacks.Count];
                itemSlots[i].SetPlugs(entry.Id, entry.Owner);
            }
            else
            {
                itemSlots[i].Clear();
            }
        }

        //backpackScrollRect.verticalNormalizedPosition = 1f;
    }

    /// <summary>
    /// 格子点击的具体响应
    /// </summary>
    private void OnSlotSelected(string name, string desc, Vector2 mousePosition)
    {
        if (detailPanel != null)
        {
            detailPanel.Show(name, desc, mousePosition);
        }
    }

    private void ClearAllSlots()
    {
        foreach (var slot in itemSlots)
            slot.Clear();
    }
}
