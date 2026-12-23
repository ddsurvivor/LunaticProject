using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>商店买卖共用面板，保留两个页签的清单，按差额一次结算。</summary>
public class InventoryPanel : UIPanel
{
    [SerializeField] private MarketItemCell cellPrefab;
    [SerializeField] private ScrollRect stock, cart, details;
    [SerializeField] private Button buy, sell, cancel, confirm;
    [SerializeField] private GameObject buySelected, sellSelected, emptyStock, emptyCart, inspection;
    [SerializeField] private Text title, stockTitle, cartTitle, merchantMoney, playerMoney, discount, summary;
    [SerializeField] private Text itemTitle, category, price, description;
    [SerializeField] private Image preview;

    private readonly List<MarketItemCell> stockCells = new();
    private readonly List<MarketItemCell> cartCells = new();
    private readonly List<ItemPack> buyingList = new();
    private readonly List<ItemPack> sellingList = new();
    private ShopData shop; // 只修改本次打开的商店副本
    private int discountPercent;
    private bool buying;
    private ItemName? inspected;
    private List<ItemPack> Stock => buying ? shop.itemPacks : GM.Ins.PLAYERPROFILE.itemPacks;
    private List<ItemPack> Cart => buying ? buyingList : sellingList;
    private static ItemData Data(ItemName name) => GM.Ins.marketSystem.marketItemListSO.GetData(name);

    /// <summary>打开新交易，先设置库存和折扣，再触发面板刷新。</summary>
    public void ShowShop(ShopData shopData, int discountPercent = 100)
    {
        shop = shopData.Clone();
        this.discountPercent = discountPercent;
        buyingList.Clear();
        sellingList.Clear();
        title.text = $"商人  No.{shop.shopId:D2}";
        discount.text = $"买入价格  {discountPercent}%";
        bool wasActive = gameObject.activeInHierarchy;
        SetMode(true);
        gameObject.SetActive(true);
        if (wasActive) UpdateDisplay();
    }

    public override void Init()
    {
        buy.onClick.AddListener(() => Switch(true));
        sell.onClick.AddListener(() => Switch(false));
        cancel.onClick.AddListener(ClosePanel);
        confirm.onClick.AddListener(OnConfirmButtonClicked);
    }

    private void OnDisable()
    {
        buyingList.Clear();
        sellingList.Clear();
    }

    private void Switch(bool purchase)
    {
        if (buying == purchase) return;
        SetMode(purchase);
        UpdateDisplay();
    }

    private void SetMode(bool purchase)
    {
        buying = purchase;
        inspected = null;
        buySelected.SetActive(buying);
        sellSelected.SetActive(!buying);
        stockTitle.text = buying ? "// 商人库存" : "// 我方库存";
        cartTitle.text = buying ? "// 购入清单" : "// 售出清单";
        ResetScroll(stock);
        ResetScroll(cart);
    }

    private static void ResetScroll(ScrollRect view)
    {
        view.StopMovement();
        view.content.anchoredPosition = Vector2.zero;
    }

    private static ItemPack Find(List<ItemPack> list, ItemName name) =>
        list.Find(p => p != null && p.itemName == name);

    /// <summary>按当前来源库存限制选中数量，确认前不转移物品。</summary>
    public void Change(ItemName name, int delta)
    {
        Inspect(name);
        var available = Find(Stock, name);
        var pack = Find(Cart, name);
        if (delta == 1 && available != null && (pack?.itemNum ?? 0) < available.itemNum && Data(name) != null)
        {
            if (pack == null) Cart.Add(new ItemPack(name, 1));
            else pack.itemNum++;
        }
        else if (delta == -1 && pack != null)
        {
            if (--pack.itemNum == 0) Cart.Remove(pack);
        }
        else return;
        UpdateDisplay();
    }

    private int UnitPrice(ItemData data, bool purchase) =>
        purchase ? Mathf.RoundToInt(data.price * (float)discountPercent / 100f) : data.price;

    /// <summary>查看当前交易方向的单价和道具说明，不改变数量。</summary>
    public void Inspect(ItemName name)
    {
        inspected = name;
        var data = Data(name);
        inspection.SetActive(true);
        itemTitle.text = name.ToString();
        preview.sprite = data?.itemIcon;
        preview.enabled = preview.sprite != null;
        price.text = data == null ? "—" : UnitPrice(data, buying).ToString("N0");
        category.text = data?.itemTag switch
        {
            ItemTag.Consumables => "消耗品",
            ItemTag.Plugins => "插件",
            ItemTag.Materials => "材料",
            _ => "其他物资"
        };
        string effect = data != null && System.Enum.IsDefined(typeof(UseType), data.useType)
            ? data.useType.ToChinese() : "暂无使用条件";
        description.text = data == null ? "缺少物品配置，无法交易。" :
            $"{data.itemDescription}\n\n<color=#ECAF42>使用条件</color>\n{effect}";
        details.content.sizeDelta = new Vector2(details.content.sizeDelta.x, description.preferredHeight + 8);
        ResetScroll(details);
    }

    public override void UpdateDisplay()
    {
        if (shop.itemPacks == null) return;
        Fill(stock, stockCells, Stock, false);
        Fill(cart, cartCells, Cart, true);
        emptyStock.SetActive(!Stock.Exists(p => p != null && p.itemNum > 0));
        emptyCart.SetActive(Cart.Count == 0);
        if (!inspected.HasValue || (Find(Stock, inspected.Value)?.itemNum ?? 0) <= 0)
        {
            var first = Stock.Find(p => p != null && p.itemNum > 0);
            if (first == null) inspection.SetActive(false);
            else Inspect(first.itemName);
        }
        string issue = Quote(out long net);
        merchantMoney.text = Balance("商人信用点", shop.coins, net);
        playerMoney.text = Balance("持有信用点", GM.Ins.PLAYERPROFILE.coins, -net);
        summary.text = $"买入 {Count(buyingList)} 件   售出 {Count(sellingList)} 件";
        if (issue != null) summary.text += $"\n<color=#FF937D>{issue}</color>";
        confirm.interactable = issue == null && (buyingList.Count + sellingList.Count > 0);
    }

    private static long Count(List<ItemPack> list)
    {
        long count = 0;
        foreach (var pack in list) count += pack.itemNum;
        return count;
    }

    private static string Balance(string label, int amount, long change)
    {
        if (change == 0) return $"{label}  {amount:N0}";
        string color = change < 0 ? "69C7E9" : "FFB337";
        return $"{label}  {amount:N0}  <color=#{color}>{change:+#,0;-#,0;}</color>";
    }

    private void Fill(ScrollRect view, List<MarketItemCell> cells, List<ItemPack> packs, bool inCart)
    {
        const int columns = 7, stride = 162;
        int index = 0;
        foreach (var pack in packs)
        {
            if (pack == null || pack.itemNum <= 0) continue;
            if (index == cells.Count) cells.Add(Instantiate(cellPrefab, view.content, false));
            var cell = cells[index];
            cell.gameObject.SetActive(true);
            ((RectTransform)cell.transform).anchoredPosition = new Vector2(index % columns * stride, -(index / columns) * stride);
            cell.Bind(this, pack, Data(pack.itemName), Find(Cart, pack.itemName)?.itemNum ?? 0, inCart);
            index++;
        }
        for (int i = index; i < cells.Count; i++) cells[i].gameObject.SetActive(false);
        float height = (index + columns - 1) / columns * stride;
        view.content.sizeDelta = new Vector2(view.content.sizeDelta.x, height);
        float y = Mathf.Clamp(view.content.anchoredPosition.y, 0, Mathf.Max(0, height - view.viewport.rect.height));
        view.content.anchoredPosition = new Vector2(0, y);
    }

    // 预览和确认共用报价，任何一边库存不足时都不执行部分交易。
    private string Quote(out long net)
    {
        net = 0;
        var profile = GM.Ins.PLAYERPROFILE;
        if (!Accumulate(buyingList, shop.itemPacks, true, ref net) ||
            !Accumulate(sellingList, profile.itemPacks, false, ref net)) return "库存或价格已变化，请调整清单";
        if (net > profile.coins) return "持有信用点不足";
        if (profile.coins - net > int.MaxValue || shop.coins + net > int.MaxValue || shop.coins + net < int.MinValue)
            return "交易金额超出范围";
        return null;
    }

    private bool Accumulate(List<ItemPack> list, List<ItemPack> source, bool purchase, ref long net)
    {
        foreach (var pack in list)
        {
            var data = Data(pack.itemName);
            if (data == null || (Find(source, pack.itemName)?.itemNum ?? 0) < pack.itemNum) return false;
            net += (long)UnitPrice(data, purchase) * pack.itemNum * (purchase ? 1 : -1);
        }
        return true;
    }

    /// <summary>重新检查双方库存与玩家余额，通过后结算并清空两个页签。</summary>
    public void OnConfirmButtonClicked()
    {
        if (buyingList.Count + sellingList.Count == 0) return;
        if (Quote(out long net) != null)
        {
            UpdateDisplay();
            return;
        }
        var profile = GM.Ins.PLAYERPROFILE;
        foreach (var pack in buyingList)
        {
            profile.AddItem(pack.itemName, pack.itemNum);
            var source = Find(shop.itemPacks, pack.itemName);
            source.itemNum -= pack.itemNum;
            if (source.itemNum == 0) shop.itemPacks.Remove(source);
        }
        foreach (var pack in sellingList)
        {
            profile.CostItem(pack.itemName, pack.itemNum);
            var target = Find(shop.itemPacks, pack.itemName);
            if (target == null) shop.itemPacks.Add(new ItemPack(pack.itemName, pack.itemNum));
            else target.itemNum += pack.itemNum;
        }
        profile.CostMoney((int)net);
        shop.coins += (int)net;
        buyingList.Clear();
        sellingList.Clear();
        UpdateDisplay();
    }
}
