using UnityEngine;
using UnityEngine.UI;

/// <summary>角色配置共用的队员卡，显示等级和可用点数或模因槽位占用。</summary>
public sealed class AttributeMember : MonoBehaviour
{
    [SerializeField] private Button button;
    private UnityEngine.Events.UnityAction selectionHandler;
    [SerializeField] private Image portrait;
    [SerializeField] private Text caption, points;
    [SerializeField] private GameObject selection, badge;

    /// <summary>参战时按实际棋子形态加载全身立绘，战外或未参战时沿用剧情存档。</summary>
    internal static Sprite LoadIllustration(Player player, PieceData piece)
    {
        int id = piece?.pieceId ?? 0;
        string name = id >= 101 && id <= 103 ? $"PC0{id - 100}01" :
            id >= 1 && id <= 3 ? $"PC0{id}C1" : player.spriteName;
        return Resources.Load<Sprite>("CG/" + name);
    }

    /// <summary>绑定本次队员及其棋子头像，未指定棋子时使用存档立绘。</summary>
    public void Bind(Player player, bool selected, UnityEngine.Events.UnityAction select, string badgeText = null, PieceData piece = null)
    {
        if (selectionHandler != null) button.onClick.RemoveListener(selectionHandler);
        selectionHandler = select;
        button.onClick.AddListener(select);
        caption.text = $"{player.NAME}\nLv.{player.Level}";
        var sprite = piece?.turnPortrait;
        bool fullBody = sprite == null || piece.turnPortraitIsFullBody;
        if (sprite == null) sprite = LoadIllustration(player, piece);
        portrait.sprite = sprite;
        portrait.enabled = sprite != null;
        portrait.preserveAspect = false;
        var viewport = (RectTransform)portrait.transform.parent;
        SpeedTimelineMarkerUI.FramePortrait(portrait, viewport.rect.size, fullBody, piece?.turnPortraitFraming);
        selection.SetActive(selected);
        badge.SetActive(badgeText != null || player.SkillPoints > 0);
        points.text = badgeText ?? "+" + player.SkillPoints;
    }
}
