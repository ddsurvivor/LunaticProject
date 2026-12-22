using System.Collections.Generic;

public class SavePanel : UIPanel
{
    public List<SaveCell> saveCells = new List<SaveCell>();

    [UnityEngine.SerializeField] private bool loadOnly; // 首页只提供读取入口

    /// <summary>按槽位编号刷新列表，避免布局顺序影响读写目标。</summary>
    public override void UpdateDisplay()
    {
        base.UpdateDisplay();
        foreach (var cell in saveCells)
        {
            GM.Ins.DM.playerprofiles.TryGetValue(cell.index, out var profile);
            cell.SetData(profile, loadOnly);
        }
    }
}
