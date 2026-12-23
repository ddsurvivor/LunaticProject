using UnityEngine;
using UnityEngine.UI;

/// <summary>模因目录项，分开显示当前查看、已装配与预装状态。</summary>
public sealed class MemeLoadoutRow : MonoBehaviour
{
    [SerializeField] private Button button;
    [SerializeField] private Text title, state;
    [SerializeField] private GameObject stripe;
    [SerializeField] private Sprite normal, equipped, selected, pending, selectedPending;
    private int id;
    private string availability;

    internal void Bind(MemeLoadoutPanel panel, MemeDefinition definition, int number, string status, bool allowed)
    {
        id = definition.id;
        title.text = $"{number:D2}   {definition.displayName}";
        availability = status;
        button.interactable = allowed;
        button.onClick.AddListener(() => panel.SelectMeme(id));
    }

    internal void Refresh(int inspectedId, int[] original, int[] draft)
    {
        int index = System.Array.IndexOf(draft, id);
        bool changed = index >= 0 && original[index] != id;
        bool focus = inspectedId == id;
        button.image.sprite = changed ? (focus ? selectedPending : pending) :
            focus ? selected : index >= 0 ? equipped : normal;
        stripe.SetActive(changed);
        state.text = index < 0 ? availability : (changed ? "预装 · " : "") + $"槽位 {index + 1:D2}";
        state.color = changed ? new Color32(255, 186, 64, 255) : new Color32(140, 199, 225, 255);
    }
}
