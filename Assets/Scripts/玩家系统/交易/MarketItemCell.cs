using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>商店库存和交易清单共用的物品格。悬停查看，点击调整清单。</summary>
public sealed class MarketItemCell : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler
{
    [SerializeField] private Image icon;
    [SerializeField] private Text caption, quantity, selected;
    [SerializeField] private GameObject highlight;
    private InventoryPanel panel;
    private bool inCart;
    private ItemName item;

    public void Bind(InventoryPanel owner, ItemPack pack, ItemData data, int reserved, bool cart)
    {
        panel = owner;
        item = pack.itemName;
        inCart = cart;
        icon.sprite = data?.itemIcon;
        icon.enabled = icon.sprite != null;
        caption.text = item.ToString();
        quantity.text = "×" + pack.itemNum;
        highlight.SetActive(!cart && reserved > 0);
        selected.text = reserved.ToString();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        ButtonSound.Play(AudioCueType.Hover);
        panel.Inspect(item);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            panel.Change(item, inCart ? -1 : 1);
        else if (eventData.button == PointerEventData.InputButton.Right)
            panel.Change(item, -1);
    }
}
