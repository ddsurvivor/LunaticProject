using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>角色配置中的随身物资，支持战外插件装卸，不执行交易或战斗扣费。</summary>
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
        public int PluginId;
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
    private Button changeMember, equipmentAction;
    private Player recipient; // 空闲插件的装配目标，已装配插件始终按持有人卸下。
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
        if (BattleScene.Ins == null)
        {
            changeMember = CreateAction(cancel, "ChangeMember", 2);
            changeMember.GetComponentInChildren<Text>().text = "切换队员";
            changeMember.onClick.AddListener(NextMember);
            equipmentAction = CreateAction(usage, "EquipmentAction", 1);
            ButtonSound.UseBusinessClick(equipmentAction);
            equipmentAction.onClick.AddListener(ChangeEquipment);
        }
        usage.onClick.AddListener(() => ShowDescription(!showingUsage));
        attributesButton.onClick.AddListener(() => ShowAttributes(null));
        memesButton.onClick.AddListener(() => ShowMemes(null));
        cancel.onClick.AddListener(() => GetComponentInParent<UITabController>().GetComponent<UIPanel>().Close());
    }

    // 复用物资栏的按钮样式，放在取消和说明按钮左侧。
    private Button CreateAction(Button template, string buttonName, int offset)
    {
        var button = Instantiate(template, transform, false);
        button.name = buttonName;
        var rect = (RectTransform)button.transform;
        var origin = ((RectTransform)cancel.transform).anchoredPosition;
        var spacing = ((RectTransform)usage.transform).anchoredPosition - origin;
        rect.anchoredPosition = origin - spacing * offset;
        return button;
    }

    private void NextMember()
    {
        var players = GM.Ins.PLAYERPROFILE.player;
        int index = System.Array.IndexOf(players, recipient);
        for (int i = 1; i <= players.Length; i++)
        {
            var next = players[(index + i) % players.Length];
            if (next == null) continue;
            recipient = next;
            UpdateEquipmentActions();
            return;
        }
    }

    private void UpdateEquipmentActions()
    {
        if (equipmentAction == null) return;
        var item = selected != null ? selected.Item : null;
        bool show = item != null && item.PluginId > 0 && BattleScene.Ins == null;
        equipmentAction.gameObject.SetActive(show);
        changeMember.gameObject.SetActive(show && item.Owner == null);
        if (!show) return;

        var players = GM.Ins.PLAYERPROFILE.player;
        if (recipient == null || !System.Array.Exists(players, p => p == recipient))
            recipient = System.Array.Find(players, p => p != null);
        var target = item.Owner ?? recipient;
        equipmentAction.interactable = target != null;
        equipmentAction.GetComponentInChildren<Text>().text = target == null ? "暂无队员" :
            item.Owner == null ? $"装配给{target.NAME}" : $"从{target.NAME}卸下";
    }

    private void ChangeEquipment()
    {
        if (BattleScene.Ins != null || GM.Ins.IsTransitioning || selected == null) return;
        var item = selected.Item;
        var target = item.Owner ?? recipient;
        if (item.PluginId <= 0 || target == null ||
            !System.Array.Exists(GM.Ins.PLAYERPROFILE.player, p => p == target)) return;

        bool equip = item.Owner == null;
        bool changed = equip ? target.TryEquip(item.PluginId) : target.TryUnequip(item.PluginId);
        if (!changed)
        {
            effect.text = equip ? "装配失败，请检查重复装配、空槽和库存。" : "卸下失败，请检查持有人。";
            return;
        }

        // 物品从库存和装备槽之间移动后，继续检视刚操作的副本。
        recipient = target;
        float scroll = grid.verticalNormalizedPosition;
        Refresh();
        var owner = equip ? target : null;
        var cell = cells.Find(c => c.gameObject.activeSelf && c.Item.PluginId == item.PluginId && c.Item.Owner == owner);
        if (cell != null) Select(cell);
        grid.verticalNormalizedPosition = scroll;
    }

    internal void ShowAttributes(Player target)
    {
        if (attributes == null) attributes = Instantiate(attributesPrefab, transform, false);
        attributes.Show(target ?? recipient);
    }

    /// <summary>从属性页返回物资，装配目标跟随刚选中的队员。</summary>
    internal void ShowSupplies(Player target)
    {
        recipient = target;
        attributes.gameObject.SetActive(false);
        UpdateEquipmentActions();
    }

    internal void ShowMemes(Player target)
    {
        loadout = MemeLoadoutPanel.OpenTeam(this, target ?? recipient);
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
                PluginId = plugin.Id, Icon = data?.icon, Count = 1, Owner = plugin.Owner, Description = data?.description,
                Usage = plugin.Owner == null ? "此插件尚未装配。战外可切换队员，确认按钮上的角色名后装配。"
                    : $"此插件正在由 {plugin.Owner.NAME} 使用。请先在战外卸下，再切换队员装配。",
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
        else UpdateEquipmentActions();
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
        UpdateEquipmentActions();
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
