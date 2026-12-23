using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>角色配置中的随身物资，只读取当前存档和已装配插件，不执行交易或战斗扣费。</summary>
public sealed class SuppliesPanel : MonoBehaviour
{
    public sealed class Entry
    {
        public string Name, Description, Effect, Usage;
        public Sprite Icon;
        public ItemTag Tag;
        public int Count;
        public int? Price;
        public Player Owner;
    }

    [SerializeField] private SuppliesCell cellPrefab;
    [SerializeField] private ScrollRect grid, details;
    [SerializeField] private Button[] filters;
    [SerializeField] private Text[] counts;
    [SerializeField] private GameObject[] highlights;
    [SerializeField] private RectTransform[] headings;
    [SerializeField] private Text money, total, itemName, category, price, description, effect;
    [SerializeField] private Image preview;
    [SerializeField] private GameObject empty, inspection;
    [SerializeField] private Button cancel, usage, attributesButton, memesButton;
    private MemeLoadoutPanel loadout;
    [SerializeField] private AttributePanel attributesPrefab;
    private AttributePanel attributes;
    [SerializeField] private Text usageCaption;
    private bool showingUsage;
    private readonly List<Entry> entries = new List<Entry>();
    private readonly List<SuppliesCell> cells = new List<SuppliesCell>();
    private SuppliesCell selected;
    private ItemTag filter;
    private static readonly string[] Names = { "其他物资", "消耗品", "插件", "材料" };

    private void Awake()
    {
        for (int i = 0; i < filters.Length; i++)
        {
            var tag = (ItemTag)i;
            filters[i].onClick.AddListener(() => SwitchTag(tag));
        }
        usage.onClick.AddListener(() => ShowDescription(!showingUsage));
        attributesButton.onClick.AddListener(() => ShowAttributes(null));
        memesButton.onClick.AddListener(() => ShowMemes(null));
        cancel.onClick.AddListener(() => GetComponentInParent<UITabController>().GetComponent<UIPanel>().Close());
    }

    internal void ShowAttributes(Player target)
    {
        if (attributes == null) attributes = Instantiate(attributesPrefab, transform, false);
        attributes.Show(target);
    }

    internal void ShowMemes(Player target)
    {
        loadout = MemeLoadoutPanel.OpenTeam(this, target);
        if (loadout != null && attributes != null) attributes.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        if (loadout != null) loadout.Close();
        if (attributes != null) attributes.gameObject.SetActive(false);
    }

    private static string UsageFor(ItemData data)
    {
        if (data == null || !System.Enum.IsDefined(typeof(UseType), data.useType))
            return "暂无使用说明。";
        if (data.useType == UseType.OutOfBattle)
            return "此物品用于战斗外，随身物资页仅供查看。";
        if (data.useType == UseType.ActiveInBattle)
            return "在战斗行动菜单中选择道具，再指定目标。取消瞄准不会消耗物品。";
        return "在角色行动时打开战斗道具菜单。满足使用条件且行动资源足够时，才能使用该物品。";
    }

    /// <summary>普通物品按库存堆栈展示，插件按副本展示并标注持有人。</summary>
    public void Refresh()
    {
        entries.Clear();
        var profile = GM.Ins.PLAYERPROFILE;
        var catalog = GM.Ins.marketSystem?.marketItemListSO;
        money.text = profile.coins.ToString("N0");
        foreach (var pack in profile.itemPacks)
        {
            if (pack == null || pack.itemNum <= 0) continue;
            var data = catalog?.GetData(pack.itemName);
            var tag = data != null && (uint)data.itemTag < Names.Length ? data.itemTag : ItemTag.All;
            entries.Add(new Entry
            {
                Name = pack.itemName.ToString(), Tag = tag, Icon = data?.itemIcon, Count = pack.itemNum,
                Price = data?.price, Description = data?.itemDescription, Usage = UsageFor(data),
                Effect = data != null && System.Enum.IsDefined(typeof(UseType), data.useType)
                    ? data.useType.ToChinese() : "未配置使用条件"
            });
        }
        foreach (var plugin in ComponentEquipment.InventoryEntries(profile.componentInventory, profile.player))
        {
            var data = GM.Ins.DM.componentConfig?.GetData(plugin.Id);
            entries.Add(new Entry
            {
                Name = data?.itemName ?? $"插件 {plugin.Id}", Tag = ItemTag.Plugins,
                Icon = data?.icon, Count = 1, Owner = plugin.Owner, Description = data?.description,
                Usage = plugin.Owner == null ? "此插件尚未装配，可在角色的装备页面查看适用槽位。"
                    : $"此插件正在由 {plugin.Owner.NAME} 使用。更换持有人前，请在原角色的装备页面卸下。",
                Effect = plugin.Owner == null ? "未装配" : $"已由 {plugin.Owner.NAME} 装配"
            });
        }
        long quantity = 0;
        var amounts = new long[counts.Length];
        foreach (var item in entries)
        {
            quantity += item.Count;
            amounts[(int)item.Tag] += item.Count;
        }
        amounts[0] = quantity;
        for (int i = 0; i < counts.Length; i++) counts[i].text = amounts[i].ToString("N0");
        total.text = $"{entries.Count} 格   /   {quantity:N0} 件";
        SwitchTag(filter);
    }

    /// <summary>分类切换后从顶部显示，首个可见格作为默认详情。</summary>
    public void SwitchTag(ItemTag tag)
    {
        filter = tag;
        for (int i = 0; i < highlights.Length; i++) highlights[i].SetActive(i == (int)tag);
        int used = 0;
        float y = 0;
        selected = null;
        // 其他物资排在已知分类之后，保持同类物品的存档顺序。
        for (int group = 1; group <= headings.Length; group++)
        {
            int index = group % headings.Length;
            var heading = headings[index];
            heading.gameObject.SetActive(false);
            if (tag != ItemTag.All && (int)tag != index) continue;
            int column = 0;
            foreach (var item in entries)
            {
                if ((int)item.Tag != index) continue;
                if (!heading.gameObject.activeSelf)
                {
                    heading.anchoredPosition = new Vector2(0, -y);
                    heading.gameObject.SetActive(true);
                    y += 38;
                }
                if (used == cells.Count) cells.Add(Instantiate(cellPrefab, grid.content, false));
                cells[used++].Bind(this, item, new Vector2(column * 167, -y));
                if (++column == 5) { column = 0; y += 168; }
            }
            if (column != 0) y += 168;
        }
        for (int i = used; i < cells.Count; i++) cells[i].gameObject.SetActive(false);
        grid.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, y);
        grid.StopMovement();
        grid.verticalNormalizedPosition = 1;
        empty.SetActive(used == 0);
        usage.gameObject.SetActive(used != 0);
        inspection.SetActive(used != 0);
        if (used > 0) Select(cells[0]);
    }

    /// <summary>更新右侧检视栏。切换物品时恢复说明的阅读起点。</summary>
    public void Select(SuppliesCell cell)
    {
        if (selected != null) selected.SetSelected(false);
        selected = cell;
        cell.SetSelected(true);
        var item = cell.Item;
        itemName.text = item.Name;
        preview.sprite = item.Icon;
        preview.enabled = item.Icon != null;
        category.text = $"{Names[(int)item.Tag]}    ×{item.Count}";
        price.text = item.Price.HasValue ? $"参考价  {item.Price:N0}" : "";
        ShowDescription(false);
    }

    private void ShowDescription(bool showUsage)
    {
        var item = selected.Item;
        showingUsage = showUsage;
        usageCaption.text = showUsage ? "返回详情" : item.Tag == ItemTag.Plugins ? "装配说明" : "使用说明";
        var content = showUsage ? item.Usage : item.Description;
        description.text = string.IsNullOrWhiteSpace(content) ? "暂无物品说明" : content;
        effect.text = item.Effect;
        float height = description.preferredHeight;
        description.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        effect.rectTransform.anchoredPosition = new Vector2(0, -height - 24);
        details.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height + 100);
        details.StopMovement();
        details.verticalNormalizedPosition = 1;
    }
}
