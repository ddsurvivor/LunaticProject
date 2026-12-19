using System;
using System.Collections.Generic;
using System.Linq;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(大地图System))]
public sealed class WorldMapEditor : OdinEditor
{
    private readonly MapBackgroundPreview preview = new MapBackgroundPreview();
    private WorldMapCheck report;
    private GameObject selected;
    private Daytime time;
    private int overlay;
    private string error;
    private Vector2 scroll;

    /// <summary>离开组件时结束预览，保留原有 Odin 字段生命周期。</summary>
    protected override void OnDisable()
    {
        preview.Dispose();
        base.OnDisable();
    }

    /// <summary>在原有地图配置上方提供只读检查和临时背景预览。</summary>
    public override void OnInspectorGUI()
    {
        var system = (大地图System)target;
        if (targets.Length != 1 || !system.gameObject.scene.IsValid() || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            base.OnInspectorGUI();
            return;
        }

        EditorGUILayout.LabelField("地图配置与背景差分", EditorStyles.boldLabel);
        if (GUILayout.Button("检查地图、节点与剧本"))
        {
            preview.Dispose();
            error = null;
            report = new WorldMapCheck();
            report.Run(system, serializedObject);
            GUIUtility.ExitGUI();
        }
        if (report != null) DrawReport();

        var maps = (system.地图 ?? Array.Empty<GameObject>()).Where(m => m).ToArray();
        if (maps.Length > 0)
        {
            if (!selected || !maps.Contains(selected))
                selected = maps.Contains(system.当前地图) ? system.当前地图 : maps.FirstOrDefault(m => m.activeSelf) ?? maps[0];
            var ids = new List<int> { 0 };
            if (system.SmallMapDict != null)
                ids.AddRange(system.SmallMapDict.Where(p => p.Key != 0 && p.Value).Select(p => p.Key).OrderBy(k => k));

            EditorGUI.BeginChangeCheck();
            selected = maps[EditorGUILayout.Popup("大地图", Array.IndexOf(maps, selected), maps.Select(m => m.name).ToArray())];
            time = (Daytime)EditorGUILayout.EnumPopup("背景时段", time);
            overlay = ids[EditorGUILayout.Popup("小地图", Math.Max(0, ids.IndexOf(overlay)),
                ids.Select(k => k == 0 ? "关闭" : k + " · " + system.SmallMapDict[k].name).ToArray())];
            bool changed = EditorGUI.EndChangeCheck();
            var local = selected.GetComponent<DaytimeSystem>();
            var clock = local ? local : serializedObject.FindProperty("daytimeSystem").objectReferenceValue as DaytimeSystem;
            GameObject group = null;
            if (clock) clock.daytimeSprites?.TryGetValue(time, out group);
            EditorGUILayout.LabelField(local ? "地图差分" : clock ? "默认差分" : "静态背景",
                clock ? group ? group.name : "未绑定" : "无时段控制");
            if (GUILayout.Button(preview.Active ? "刷新预览" : "在 Scene 视图预览") || changed && preview.Active)
            {
                preview.Dispose();
                error = null;
                try
                {
                    var states = maps.ToDictionary(m => m, m => m == selected);
                    if (system.SmallMapDict != null)
                        foreach (var pair in system.SmallMapDict)
                            if (pair.Value) states.Add(pair.Value, overlay != 0 && pair.Key == overlay);
                    if (clock)
                    {
                        if (!group || group == selected || !group.transform.IsChildOf(selected.transform))
                            throw new InvalidOperationException("该时段未绑定本图下的背景组，请检查差分归属。");
                        foreach (var child in clock.daytimeSprites.Values.Where(c => c).Distinct())
                            if (child != selected && child.transform.IsChildOf(selected.transform))
                                states.Add(child, child == group);
                    }
                    if (states.Keys.Any(o => o.scene != system.gameObject.scene || system.transform.IsChildOf(o.transform)))
                        throw new InvalidOperationException("预览对象必须在当前场景内且不能包含地图管理器。");
                    var cover = serializedObject.FindProperty("startupMapCover").objectReferenceValue as GameObject;
                    if (cover && cover.scene == selected.scene && !system.transform.IsChildOf(cover.transform)) states.Add(cover, false);
                    preview.Show(states);
                    if (!selected.activeInHierarchy || group && !group.activeInHierarchy ||
                        overlay != 0 && !system.SmallMapDict[overlay].activeInHierarchy)
                    {
                        preview.Dispose();
                        error = "地图、背景或小地图的父级未启用。";
                    }
                }
                catch (Exception e)
                {
                    preview.Dispose();
                    error = e is ArgumentException ? "存在重复注册的对象，请先检查地图配置。" : e.Message;
                }
                GUIUtility.ExitGUI();
            }
        }
        if (preview.Active)
        {
            EditorGUILayout.HelpBox("正在预览背景与叠层，未模拟任务进度。退出后还原。", MessageType.Info);
            if (GUILayout.Button("结束预览并还原")) preview.Dispose();
        }
        if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Warning);
        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(preview.Active)) base.OnInspectorGUI();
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
