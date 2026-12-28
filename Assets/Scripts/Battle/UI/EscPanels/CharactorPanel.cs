using System;
using UnityEngine;
using UnityEngine.UI;

public class CharactorPanel : UIPanel
{
    public Player player;
    public int unitID;
    public PieceData pieceData;
    public Text nameText;
    public Image avatarImage;
    
    public PieceInfoPanel pieceInfoPanel;

    private void Start()
    {
        player = GM.Ins.PLAYERPROFILE.GetPlayer(0);
        SetPlayer(player, player.GetPieceIdForSlot(0));
    }

    public void SetPlayer(Player player, int unitID)
    {
        this.player = player;
        this.unitID = unitID;
        var actor = BattleScene.Ins?.BM?.FindPlayerPiece(player);
        pieceData = actor?.pieceData ?? GM.Ins.DM.pieceDataListSO.GetPieceData(unitID);
        //RefreshUI();
        avatarImage.sprite = AttributeMember.LoadIllustration(player, actor?.pieceData);
        nameText.text = player.NAME;
        pieceInfoPanel.SetPlayer(player, pieceData);
        MemeLoadoutPanel.EnsureCharacterEntry(this);
    }
}