using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>角色配置的属性分配页，确认前仅预览当前队员的增量。</summary>
public sealed class AttributePanel : MonoBehaviour
{
    [System.Serializable]
    private class Row
    {
        public Button plus, minus;
        public Text title, value;
        public Image[] segments;
    }

    [SerializeField] private AttributeMember memberPrefab;
    [SerializeField] private ScrollRect roster;
    [SerializeField] private Button supplies, reset, confirm, memes;
    [SerializeField] private Text caption, experience, remaining, health, energy, critical, action;
    [SerializeField] private Image portrait;
    [SerializeField] private Row[] rows;
    private readonly List<AttributeMember> cards = new List<AttributeMember>();
    private readonly int[] pending = new int[5]; // 顺序与 Player.AccessAttribute 一致
    private Player selected;
    private int slot;
    private int Spent => pending[0] + pending[1] + pending[2] + pending[3] + pending[4];

    private void Awake()
    {
        supplies.onClick.AddListener(() => gameObject.SetActive(false));
        memes.onClick.AddListener(() => GetComponentInParent<SuppliesPanel>().ShowMemes(selected));
        reset.onClick.AddListener(ResetPreview);
        confirm.onClick.AddListener(Apply);
        for (int i = 0; i < rows.Length; i++)
        {
            int index = i;
            rows[i].plus.onClick.AddListener(() => Change(index, 1));
            rows[i].minus.onClick.AddListener(() => Change(index, -1));
        }
    }

    /// <summary>重新读取当前存档，默认选中第一位有效队员。</summary>
    public void Show(Player target = null)
    {
        var players = GM.Ins.PLAYERPROFILE.player;
        int first = System.Array.FindIndex(players, p => p != null);
        if (first < 0) return;
        gameObject.SetActive(true);
        roster.StopMovement();
        roster.content.anchoredPosition = Vector2.zero;
        int requested = target == null ? -1 : System.Array.IndexOf(players, target);
        Select(requested >= 0 ? requested : first);
    }

    private void OnDisable()
    {
        selected = null;
        System.Array.Clear(pending, 0, pending.Length);
    }

    private void Select(int index)
    {
        var players = GM.Ins.PLAYERPROFILE.player;
        slot = index;
        selected = players[index];
        int count = 0;
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] == null) continue;
            int id = i;
            if (count == cards.Count) cards.Add(Instantiate(memberPrefab, roster.content, false));
            var card = cards[count];
            card.gameObject.SetActive(true);
            ((RectTransform)card.transform).anchoredPosition = new Vector2(0, -86 * count++);
            card.Bind(players[i], i == slot, () => { if (slot != id) Select(id); });
        }
        for (int i = count; i < cards.Count; i++) cards[i].gameObject.SetActive(false);
        roster.content.sizeDelta = new Vector2(roster.content.sizeDelta.x, count * 86);
        caption.text = $"{selected.NAME}  <size=24>Lv.{selected.Level}</size>";
        portrait.sprite = Resources.Load<Sprite>("CG/" + selected.spriteName);
        portrait.enabled = portrait.sprite != null;
        int required = selected.Level >= 30 ? -1 : GM.Ins.DM.levelUpConfig.GetRequiredExpForLevel(selected.Level + 1);
        experience.text = required > 0 ? $"{selected.Exp} / {required} EXP" : "已满级";
        ResetPreview();
    }

    private void Change(int index, int delta)
    {
        if (pending[index] + delta < 0 || delta > 0 && Spent >= selected.SkillPoints) return;
        pending[index] += delta;
        GM.Ins.AM.PlayAudio(AudioCueType.AddPointButton);
        Refresh();
    }

    private void ResetPreview()
    {
        System.Array.Clear(pending, 0, pending.Length);
        Refresh();
    }

    private void Apply()
    {
        // 确认时再次核对存档归属和余额，避免写入已被替换的队员。
        var players = GM.Ins.PLAYERPROFILE.player;
        if (slot >= players.Length || players[slot] != selected)
        {
            gameObject.SetActive(false);
            return;
        }
        int cost = Spent;
        if (cost <= 0 || cost > selected.SkillPoints)
        {
            ResetPreview();
            return;
        }
        for (int i = 0; i < pending.Length; i++)
            if (pending[i] > 0) selected.AccessAttribute(i, AttrOp.Add, pending[i]);
        selected.SkillPoints -= cost;
        Select(slot);
    }

    private static string Preview(int value, int bonus, string unit = "")
    {
        return value + unit + (bonus > 0 ? $" <color=#FFB337>+{bonus}{unit}</color>" : "");
    }

    private void Refresh()
    {
        int left = selected.SkillPoints - Spent;
        remaining.text = left.ToString("D2");
        reset.interactable = Spent > 0;
        confirm.interactable = reset.interactable && left >= 0;
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int value = selected.AccessAttribute(i, AttrOp.Get);
            row.title.text = selected.GetAttrName(i);
            row.value.text = Preview(value, pending[i]);
            row.minus.interactable = pending[i] > 0;
            row.plus.interactable = left > 0;
            // 超出默认刻度时按比例缩放，最后一格始终标识待确认的增量。
            int total = value + pending[i];
            int length = row.segments.Length;
            int filled = Mathf.Min(length, total);
            int baseCells = pending[i] == 0 ? filled : Mathf.FloorToInt(value * (float)length / Mathf.Max(length, total));
            for (int j = 0; j < length; j++)
                row.segments[j].color = j < baseCells ? new Color32(197,188,167,255) :
                    j < filled ? new Color32(236,166,47,255) : new Color32(38,52,73,255);
        }

        // 与角色详情页使用相同的槽位编号，按 UnitAttrCenter 的基础战斗属性预览。
        var data = GM.Ins.DM.pieceDataListSO.GetPieceData(slot + 1);
        if (data == null)
        {
            health.text = energy.text = critical.text = action.text = "—";
            return;
        }
        int Get(int i) => selected.AccessAttribute(i, AttrOp.Get);
        health.text = Preview(data.maxHealth + Get(2) * 2, pending[2] * 2);
        energy.text = Preview(data.maxMana + Get(0) * 2, pending[0] * 2);
        int crit = Mathf.Clamp(data.critRate + (Get(3) + Get(4)) * 2, 0, 100);
        critical.text = Preview(crit, Mathf.Min(100 - crit, (pending[3] + pending[4]) * 2), "%");
        action.text = data.maxMovePoint.ToString();
    }
}
