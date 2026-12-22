using UnityEngine;
using UnityEngine.UI;

/// <summary>物资格复用预置的名称、数量、图标和选中框。</summary>
public sealed class SuppliesCell : MonoBehaviour
{
    [SerializeField] private Button button;
    [SerializeField] private Text caption, count;
    [SerializeField] private Image icon;
    [SerializeField] private GameObject selection;
    private SuppliesPanel panel;

    public SuppliesPanel.Entry Item { get; private set; }

    private void Awake() => button.onClick.AddListener(() => panel.Select(this));

    /// <summary>复用时同时刷新装配标记与图标，避免上一分类残留。</summary>
    public void Bind(SuppliesPanel owner, SuppliesPanel.Entry item, Vector2 position)
    {
        panel = owner;
        Item = item;
        ((RectTransform)transform).anchoredPosition = position;
        caption.text = item.Name;
        count.text = item.Owner == null ? $"×{item.Count}" : $"{item.Owner.NAME}已装配";
        icon.sprite = item.Icon;
        icon.enabled = item.Icon != null;
        SetSelected(false);
        gameObject.SetActive(true);
    }

    public void SetSelected(bool selected) => selection.SetActive(selected);
}
