using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class MemeLoadoutPanel
{
    [Serializable]
    private sealed class Slot
    {
        public Button button;
        public Text title, state;
        public Image icon;
        public GameObject stripe, marker;
    }

    [Serializable]
    private struct Icon
    {
        public int id;
        public Sprite sprite;
    }

    [SerializeField] private AttributeMember memberPrefab;
    [SerializeField] private MemeLoadoutRow rowPrefab;
    [SerializeField] private ScrollRect members, catalogList, details;
    [SerializeField] private Button attributes, supplies, clear, confirm, cancel;
    [SerializeField] private Text subtitle, count, title, detail, feedback, confirmText, clearText;
    [SerializeField] private Image preview;
    [SerializeField] private Sprite emptySlot, equippedSlot, pendingSlot, fallback;
    [SerializeField] private Slot[] slots;
    [SerializeField] private Icon[] icons;
    private readonly List<MemeLoadoutRow> rows = new();

    private void Build(SuppliesPanel menu)
    {
        attributes.interactable = supplies.interactable = menu != null;
        attributes.onClick.AddListener(() => { Close(); menu.ShowAttributes(player); });
        supplies.onClick.AddListener(Close);
        cancel.onClick.AddListener(Close);
        confirm.onClick.AddListener(() => TryConfirm());
        confirmText.text = battle == null ? "确认装配" : "确认换装 · 2 AP";
        clear.onClick.AddListener(() => SelectMeme(0));
        for (int i = 0; i < slots.Length; i++)
        {
            int index = i;
            slots[i].button.onClick.AddListener(() => SelectSlot(index));
        }

        // 战斗与角色详情入口绑定原角色，只有队伍菜单可切换队员。
        int memberCount = 0;
        for (int slot = 0; slot < profile.player.Length; slot++)
        {
            var person = profile.player[slot];
            if (menu == null && person != player) continue;
            if (person == null) continue;
            var card = Instantiate(memberPrefab, members.content, false);
            ((RectTransform)card.transform).anchoredPosition = new Vector2(0, -86 * memberCount++);
            int used = person.memeSlots?.Take(MemeEquipment.SlotCount).Count(id => id > 0) ?? 0;
            var piece = person == player ? data : GM.Ins.DM.pieceDataListSO.GetPieceData(person.GetPieceIdForSlot(slot));
            card.Bind(person, person == player, () =>
            {
                if (menu != null && person != player) menu.ShowMemes(person);
            }, $"{used}/{MemeEquipment.SlotCount}", piece);
        }
        members.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, memberCount * 86);
        int unlocked = 0;
        var progress = battle != null ? battle.memeService.EquipmentProgress : profile.memeProgress;
        if (catalog?.memes != null)
            foreach (var meme in catalog.memes.Where(m => m != null).OrderBy(m => m.id))
            {
                bool available = progress?.IsUnlocked(meme.id) == true;
                if (available) unlocked++;
                string status = !meme.enabled || !meme.IsValid() ? "不可用" : !available ? "未解锁" :
                    profile.memeProgress?.IsUnlocked(meme.id) == true ? "已解锁" : "教学可用";
                var row = Instantiate(rowPrefab, catalogList.content, false);
                ((RectTransform)row.transform).anchoredPosition = new Vector2(0, -62 * rows.Count);
                row.Bind(this, meme, rows.Count + 1, status, battle?.Training?.AllowsMeme(actor, meme.id) != false);
                rows.Add(row);
            }
        count.text = $"已解锁  {unlocked} / {rows.Count}";
        catalogList.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, rows.Count * 62);
    }

    private Sprite IconFor(int id)
    {
        foreach (var icon in icons)
            if (icon.id == id) return icon.sprite;
        return fallback;
    }

    private void Refresh()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            bool changed = original[i] != draft[i];
            slot.marker.SetActive(selectedSlot == i);
            slot.stripe.SetActive(changed);
            slot.button.image.sprite = changed ? pendingSlot : draft[i] == 0 ? emptySlot : equippedSlot;
            slot.title.text = MemeLoadoutInfo.Name(catalog, draft[i]);
            slot.state.text = $"槽位 {i + 1:D2}  ·  " + (changed ? "待确认" : draft[i] == 0 ? "未装配" : "已装配");
            slot.icon.sprite = IconFor(draft[i]);
        }
        foreach (var row in rows) row.Refresh(inspectedId, original, draft);
        clear.interactable = draft[selectedSlot] != 0 && battle?.Training?.AllowsMeme(actor, 0) != false;
        clearText.text = $"清空槽位 {selectedSlot + 1:D2}";
        title.text = inspectedId == 0 ? "选择模因" : MemeLoadoutInfo.Name(catalog, inspectedId);
        preview.sprite = IconFor(inspectedId);
        detail.text = MemeLoadoutInfo.Describe(catalog?.GetDefinition(inspectedId)) + "\n\n" +
            MemeLoadoutInfo.Sources(player, data, actor, catalog) +
            "\n\n自由槽只接受已解锁词条。解锁由剧情、成长或配方授予，固有来源不占槽位。";
        details.StopMovement();
        details.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, detail.preferredHeight + 10);
        details.content.anchoredPosition = Vector2.zero;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        string error = ConfirmError();
        confirm.interactable = error == null;
        subtitle.text = battle == null ? "战外免费装配   ·   选择槽位后点击模因" :
            "战内换装 2 AP   ·   当前 " + (actor != null ? actor.unitAttrCenter.CurMovePoint.ToString() : "—") + " AP";
        feedback.text = message ?? error ?? "配置有效，确认后生效。";
        feedback.color = message != null ? new Color(1, .73f, .48f) : new Color(.75f, .84f, .89f);
    }
}
