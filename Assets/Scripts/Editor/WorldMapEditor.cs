using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(大地图System))]
public sealed class WorldMapEditor : OdinEditor
{
    private WorldMapCheck report;
    private Vector2 scroll;

    /// <summary>在原有地图配置上方提供只读检查。</summary>
    public override void OnInspectorGUI()
    {
        var system = (大地图System)target;
        if (targets.Length != 1 || !system.gameObject.scene.IsValid() || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            base.OnInspectorGUI();
            return;
        }

        EditorGUILayout.LabelField("地图配置检查", EditorStyles.boldLabel);
        if (GUILayout.Button("检查地图、节点与剧本"))
        {
            report = new WorldMapCheck();
            report.Run(system, serializedObject);
            GUIUtility.ExitGUI();
        }
        if (report != null) DrawReport();
        base.OnInspectorGUI();
    }

    private void DrawReport()
    {
        EditorGUILayout.LabelField($"上次检查 · {report.Nodes} 个节点 · {report.Files} 份剧本 · {report.Issues.Count} 项提示");
        if (report.Issues.Count == 0) return;
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(230));
        foreach (var item in report.Issues)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.HelpBox(item.text, MessageType.Warning);
            if (item.obj && GUILayout.Button("定位", GUILayout.Width(44))) EditorGUIUtility.PingObject(item.obj);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();
    }
}
