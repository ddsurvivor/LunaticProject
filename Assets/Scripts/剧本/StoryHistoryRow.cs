using UnityEngine;
using UnityEngine.UI;

/// <summary>复用预制的分隔线、头像和正文，按实际换行高度排版。</summary>
public sealed class StoryHistoryRow : MonoBehaviour
{
    [SerializeField] private Image background;
    [SerializeField] private GameObject iconBacking;
    [SerializeField] private Image portrait;
    [SerializeField] private Text speaker;
    [SerializeField] private Text body;
    [SerializeField] private Text scene;
    [SerializeField] private Sprite narrationBackground, dialogueBackground, choiceBackground, dividerBackground, documentIcon;

    /// <summary>将条目放在列表中的指定位置，返回下一条的顶部偏移。</summary>
    public float Bind(StoryHistoryPanel.Entry entry, float offset, bool divider)
    {
        gameObject.SetActive(true);
        var rect = (RectTransform)transform;
        rect.anchoredPosition = new Vector2(0, -offset);
        scene.gameObject.SetActive(divider);
        speaker.gameObject.SetActive(!divider);
        iconBacking.SetActive(!divider);
        body.gameObject.SetActive(!divider);
        float height = 96;
        if (divider)
        {
            scene.text = entry.Story;
            background.sprite = dividerBackground;
        }
        else
        {
            bool narration = string.IsNullOrEmpty(entry.Speaker);
            background.sprite = entry.Choice ? choiceBackground : narration ? narrationBackground : dialogueBackground;
            speaker.text = entry.Choice ? "已选分支" : narration ? "旁白" : entry.Speaker;
            speaker.color = entry.Choice ? new Color32(239, 173, 53, 255) : new Color32(231, 225, 208, 255);
            portrait.sprite = documentIcon;
            if (!narration && !entry.Choice)
            {
                var piece = GM.Ins?.DM?.pieceDataListSO?.pieceDataList?.Find(p => p != null && p.pieceName == entry.Speaker);
                if (piece?.turnPortrait != null) portrait.sprite = piece.turnPortrait;
            }
            body.text = entry.Text;
            body.fontStyle = entry.Choice ? FontStyle.Bold : FontStyle.Normal;
            height = Mathf.Max(entry.Choice ? 112 : 96, body.preferredHeight + 40);
        }
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        return offset + height;
    }
}
