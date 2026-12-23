using System.Collections.Generic;
using UnityEngine;

/// <summary>附着现有战斗 Canvas 的顶部速度条；头像按行动顺序排成单行。</summary>
public sealed class SpeedTimelineUI : MonoBehaviour
{
    [SerializeField] private RectTransform track; // 队列头像的横向显示区域。
    [SerializeField] private SpeedTimelineMarkerUI markerTemplate; // 隐藏的头像模板，运行时按棋子复制。
    [SerializeField] private UnityEngine.UI.Text roundLabel;
    [SerializeField] private RectTransform rail;
    private const float PortraitStep = 72f;
    private const float ActiveExtra = 40f;
    private int displayedRound = -1;
    private BattleManager battle;
    private readonly Dictionary<PieceController, SpeedTimelineMarkerUI> markers = new();
    private readonly List<PieceController> removed = new();
    private readonly List<PieceController> lanePieces = new();
    private readonly Dictionary<int, Sprite> playerPortraits = new();
    private System.Comparison<PieceController> compareActionOrder;

    /// <summary>在战斗 Canvas 下创建并绑定速度条；未指定预制体时从 Resources 加载，缺失则返回 null。</summary>
    public static SpeedTimelineUI Create(Canvas canvas, BattleManager manager, SpeedTimelineUI prefab = null)
    {
        if (prefab == null) prefab = Resources.Load<SpeedTimelineUI>("UI/SpeedTimeline");
        if (prefab == null)
        {
            Debug.LogError("缺少速度条预制体 Resources/UI/SpeedTimeline", manager);
            return null;
        }
        var ui = Instantiate(prefab, canvas.transform, false);
        ui.battle = manager;
        ui.gameObject.SetActive(true);
        return ui;
    }

    /// <summary>供预制体生成器绑定轨道和头像模板，运行时沿用保存的引用。</summary>
    public void Configure(RectTransform trackRect, SpeedTimelineMarkerUI template)
    {
        track = trackRect;
        markerTemplate = template;
    }

    private void LateUpdate()
    {
        if (battle == null) return; // 允许预制体在编辑器中独立预览。
        if (!battle.SpeedTurnsActive)
        {
            gameObject.SetActive(false);
            return;
        }
        // 回滚时同样从战斗管理器读取当前回合。
        if (roundLabel != null && displayedRound != battle.TunrNumber)
        {
            displayedRound = battle.TunrNumber;
            roundLabel.text = displayedRound.ToString("D2");
        }
        var participants = battle.SpeedParticipants();
        // 人数超过轨道容量时缩小头像，仍为当前者预留放大与间隔。
        float required = participants.Count * PortraitStep + (participants.Contains(battle.ActivePiece) ? ActiveExtra : 0);
        float markerScale = Mathf.Min(1f, track.rect.width / Mathf.Max(1f, required));
        float railWidth = required * markerScale;
        if (rail != null && !Mathf.Approximately(rail.rect.width, railWidth))
            rail.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, railWidth);
        // 同步动态参战者，死亡或离场后移除对应头像。
        removed.Clear();
        foreach (var old in markers.Keys)
            if (!participants.Contains(old)) removed.Add(old);
        foreach (var old in removed)
        {
            Destroy(markers[old].Rect.gameObject);
            markers.Remove(old);
        }
        foreach (var piece in participants)
        {
            if (!markers.TryGetValue(piece, out var marker))
            {
                marker = Instantiate(markerTemplate, track, false);
                marker.name = piece.name;
                marker.gameObject.SetActive(true);
                // 优先专用头像，缺失时依次回退角色立绘和棋子精灵。
                Sprite sprite = piece.pieceData?.turnPortrait;
                bool fullBody = sprite == null || piece.pieceData.turnPortraitIsFullBody;
                if (sprite == null && piece.isPlayerPiece)
                {
                    int id = piece.pieceID;
                    if (!playerPortraits.TryGetValue(id, out sprite))
                    {
                        sprite = Resources.Load<Sprite>(id > 100 ? "CG/PC0" + (id - 100) + "01" : "CG/PC0" + id + "C1");
                        playerPortraits[id] = sprite;
                    }
                }
                if (sprite == null && piece.pieceDisplay != null && piece.pieceDisplay.pieceSpriteRenderer != null)
                    sprite = piece.pieceDisplay.pieceSpriteRenderer.sprite;
                marker.BindPortrait(sprite, fullBody, piece.pieceData?.turnPortraitFraming);
                marker.BindSelection(piece, SelectPortrait);
                markers.Add(piece, marker);
            }
            bool active = battle.ActivePiece == piece;
            marker.SetState(active, piece.isPlayerPiece);
            marker.SetOverflow(battle.ActionProgress(piece));
            marker.Rect.localScale = Vector3.one * markerScale * (active ? 1.15f : 1f);
            if (active) marker.Rect.SetAsLastSibling();
        }
        LayoutLane(participants, markerScale);
    }

    private void SelectPortrait(PieceController piece)
    {
        var scene = BattleScene.Ins;
        if (scene != null && scene.BM == battle) scene.CM?.TrySelectPortraitUnit(piece);
    }

    private void LayoutLane(List<PieceController> participants, float markerScale)
    {
        lanePieces.Clear();
        lanePieces.AddRange(participants);
        compareActionOrder ??= battle.CompareActionOrder;
        // 尚未同步入队的新参战者保持本帧来源次序，不以 InstanceID 代替注册顺序。
        for (int i = 1; i < lanePieces.Count; i++)
        {
            var piece = lanePieces[i];
            int previous = i - 1;
            while (previous >= 0 && compareActionOrder(piece, lanePieces[previous]) < 0)
            {
                lanePieces[previous + 1] = lanePieces[previous];
                previous--;
            }
            lanePieces[previous + 1] = piece;
        }
        if (lanePieces.Count == 0) return;
        // 轨道预留最大宽度，底板和头像只占实际参战人数所需的空间。
        float x = -track.rect.width;
        foreach (var piece in lanePieces)
        {
            float width = (PortraitStep + (piece == battle.ActivePiece ? ActiveExtra : 0f)) * markerScale;
            markers[piece].Rect.anchoredPosition = new Vector2(x + width * .5f, 0);
            x += width;
        }
    }
}
