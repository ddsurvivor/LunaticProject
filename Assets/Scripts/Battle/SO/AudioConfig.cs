using System.Collections.Generic;
using UnityEngine;
using Sirenix.OdinInspector; // 引入 Odin 命名空间

/// <summary>
/// 音频提示类型枚举（显式赋值，防止序列化错乱）
/// </summary>
public enum AudioCueType
{
    [LabelText("点击")] Click = 10,
    [LabelText("关闭")] Close = 20,
    [LabelText("鼠标移入")] Hover = 30,
    [LabelText("展开")] Expand = 40,
    [LabelText("收起")] Collapse = 50,
    [LabelText("确认")] Confirm = 60,
    [LabelText("取消")] Cancel = 70,
    [LabelText("选中")] Select = 80,
    // 聚能充满、启动、退出
    [LabelText("聚能充满")] ChargeFull = 90,
    [LabelText("聚能启动")] ChargeStart = 100,
    [LabelText("聚能退出")] ChargeExit = 110,
    [LabelText("夹击触发")] PincerTrigger = 120,
    [LabelText("专长发动")] SpecialtyActivate = 130,
    [LabelText("加点按钮")] AddPointButton = 140,
    [LabelText("治疗")] Heal = 150,
    [LabelText("装备插件")] Equip = 160,
}

[CreateAssetMenu(fileName = "AudioConfig", menuName = "Config/Audio Config")]
public class AudioConfig : SerializedScriptableObject
{
    [Title("UI 音效配置表")]
    [DictionaryDrawerSettings(KeyLabel = "音频提示类型", ValueLabel = "资源路径 / 键值")]
    [SerializeField]
    private Dictionary<AudioCueType, string> audioMap = new Dictionary<AudioCueType, string>();

    /// <summary>
    /// 根据音频提示类型获取对应的 string 路径
    /// </summary>
    public string GetAudioPath(AudioCueType type)
    {
        if (audioMap == null)
        {
            Debug.LogError("[AudioConfig] 音频字典未实例化！");
            return string.Empty;
        }

        // 旧表没有单独的收起音，沿用关闭音，保留后续独立配置的优先级。
        if (type == AudioCueType.Collapse && !audioMap.ContainsKey(type)) type = AudioCueType.Close;
        if (audioMap.TryGetValue(type, out string path))
        {
            return path;
        }

        Debug.LogWarning($"[AudioConfig] 未找到音频提示类型 {type} 对应的配置。");
        return string.Empty;
    }

#if UNITY_EDITOR
    //[Button("自动填充所有音频类型", ButtonSizes.Medium)]
    [GUIColor(0.3f, 0.8f, 0.3f)] 
    private void PopulateAllEnumTypes()
    {
        if (audioMap == null) audioMap = new Dictionary<AudioCueType, string>();
        
        foreach (AudioCueType type in System.Enum.GetValues(typeof(AudioCueType)))
        {
            if (!audioMap.ContainsKey(type))
            {
                audioMap.Add(type, string.Empty);
            }
        }
    }
#endif
}