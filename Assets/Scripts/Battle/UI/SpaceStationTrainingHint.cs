using UnityEngine;

/// <summary>沿用战斗教程字体和面板样式，显示不拦截世界点击的当前教学目标。</summary>
public sealed class SpaceStationTrainingHint : MonoBehaviour
{
    [SerializeField] private UnityEngine.UI.Text label;

    /// <summary>在教学窗口所属的根画布显示预置目标条，不拦截棋盘输入。</summary>
    public static SpaceStationTrainingHint Create(UnityEngine.UI.Text template)
    {
        var canvas = template.GetComponentInParent<Canvas>(true).rootCanvas;
        return Instantiate(Resources.Load<SpaceStationTrainingHint>("UI/SpaceStationTrainingHint"), canvas.transform, false);
    }

    /// <summary>只更新当前目标说明；教学流程由真实战斗事件推进。</summary>
    public void SetInstruction(string text) => label.text = text;
}
