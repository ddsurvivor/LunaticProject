using UnityEngine;
using UnityEngine.UI;

/// <summary>角色配置共用的队员卡，显示等级和可用点数或模因槽位占用。</summary>
public sealed class AttributeMember : MonoBehaviour
{
    [SerializeField] private Button button;
    [SerializeField] private Image portrait;
    [SerializeField] private Text caption, points;
    [SerializeField] private GameObject selection, badge;

    public void Bind(Player player, bool selected, UnityEngine.Events.UnityAction select, string badgeText = null)
    {
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(select);
        caption.text = $"{player.NAME}\nLv.{player.Level}";
        portrait.sprite = Resources.Load<Sprite>("CG/" + player.spriteName);
        portrait.enabled = portrait.sprite != null;
        selection.SetActive(selected);
        badge.SetActive(badgeText != null || player.SkillPoints > 0);
        points.text = badgeText ?? "+" + player.SkillPoints;
    }
}
