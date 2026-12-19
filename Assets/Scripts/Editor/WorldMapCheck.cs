using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OfficeOpenXml;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>检查当前场景的地图注册、节点和关联剧本，不调用运行时切图或写入玩家档案。</summary>
internal sealed class WorldMapCheck
{
    internal readonly List<(string text, Object obj)> Issues = new List<(string, Object)>();
    internal int Nodes;
    internal int Files;
    private readonly HashSet<string> names = new HashSet<string>();
    private readonly HashSet<string> scripts = new HashSet<string>();
    private readonly Queue<string> pending = new Queue<string>();
    private readonly HashSet<GameObject> roots = new HashSet<GameObject>();
    private readonly Dictionary<string, int> progress = new Dictionary<string, int>();
    private 大地图System system;

    internal void Run(大地图System owner, SerializedObject data)
    {
        system = owner;
        string scene = owner.gameObject.scene.path;
        if (!string.IsNullOrEmpty(scene) && !EditorBuildSettings.scenes.Any(s => s.enabled && s.path == scene))
            Issues.Add(("当前场景未启用构建，请按目标版本核对。", owner));
        var fallback = data.FindProperty("daytimeSystem").objectReferenceValue as DaytimeSystem;
        var maps = owner.地图 ?? Array.Empty<GameObject>();
        if (!owner.mapRoot) Issues.Add(("未指定 mapRoot，无法收集任务节点。", owner));
        if (maps.Length == 0) Issues.Add(("地图数组为空。", owner));
        for (int i = 0; i < maps.Length; i++)
        {
            var map = maps[i];
            if (!Register(map, $"地图 [{i}]")) continue;
            if (!names.Add(map.name)) Issues.Add(($"地图名重复：{map.name}", map));
            CheckBackground(map, map.GetComponent<DaytimeSystem>() ?? fallback);
        }
        string initial = data.FindProperty("initialMapName").stringValue;
        if (!string.IsNullOrEmpty(initial) && !names.Contains(initial))
            Issues.Add(($"初始地图未注册：{initial}", owner));
        if (owner.当前地图 && !roots.Contains(owner.当前地图))
            Issues.Add(("当前地图不在地图数组内。", owner.当前地图));

        if (owner.SmallMapDict != null)
            foreach (var pair in owner.SmallMapDict)
            {
                if (pair.Key == 0) Issues.Add(("小地图编号 0 保留给关闭状态。", owner));
                Register(pair.Value, $"小地图 {pair.Key}");
            }

        AddScript(data.FindProperty("firstNode").stringValue, owner, "首个剧本");
        var nodes = owner.mapRoot ? owner.mapRoot.GetComponentsInChildren<任务节点>(true) : Array.Empty<任务节点>();
        if (owner.mapRoot)
        {
            var ids = new HashSet<string>();
            foreach (var node in nodes)
            {
                Nodes++;
                string id = node.name.Replace("(Clone)", "");
                if (!ids.Add(id)) Issues.Add(($"节点 {id} 重复，共享同一进度。", node));
                if (!roots.Any(root => node.transform.IsChildOf(root.transform)))
                    Issues.Add(($"节点 {id} 不在已注册的地图下。", node));
                if (node.前置任务要求 == null || node.前置任务进度要求 == null ||
                    node.前置任务要求.Length != node.前置任务进度要求.Length)
                    Issues.Add(($"节点 {id} 的前置名称和进度数量不一致或数组为空引用。", node));
                else if (node.前置任务要求.Any(k => string.IsNullOrWhiteSpace(k) || k == id))
                    Issues.Add(($"节点 {id} 的前置名称为空或指向自己。", node));
                if (node.iconIndex < 0 || node.按钮节点图片 == null || node.iconIndex >= node.按钮节点图片.Length ||
                    !node.按钮节点图片[node.iconIndex])
                    Issues.Add(($"节点 {id} 的图标索引无效或图片未绑定。", node));
                if (!node.button || !node.icon || !node.detialInfoPanel || !node.smallPanel)
                    Issues.Add(($"节点 {id} 的按钮、图标或详情面板引用缺失。", node));
                AddScript(id, node, "节点");
            }
        }
        // 只遍历当前场景入口可引用的剧本，防止其他章节的地图被误报。
        while (pending.Count > 0) ReadScript(pending.Dequeue());
        // 进度也可能由外部剧本写入，未找到来源时只提示复核。
        foreach (var node in nodes)
        {
            if (node.前置任务要求 == null || node.前置任务进度要求 == null) continue;
            for (int i = 0; i < Math.Min(node.前置任务要求.Length, node.前置任务进度要求.Length); i++)
            {
                string key = node.前置任务要求[i];
                int required = node.前置任务进度要求[i];
                if (string.IsNullOrWhiteSpace(key) || required <= 0) continue;
                if (!progress.TryGetValue(key, out int value) || value < required)
                    Issues.Add(($"{node.name} 需要 {key} ≥ {required}，扫描范围内未见对应 SAVE 或 END。", node));
            }
        }
    }

    private bool Register(GameObject obj, string label)
    {
        if (!obj || obj.scene != system.gameObject.scene)
        {
            Issues.Add(($"{label} 为空或不属于当前场景。", system));
            return false;
        }
        if (!roots.Add(obj)) Issues.Add(($"{label} 重复注册 {obj.name}。", obj));
        if (system.mapRoot && !obj.transform.IsChildOf(system.mapRoot.transform))
            Issues.Add(($"{label} {obj.name} 不在 mapRoot 下。", obj));
        return true;
    }

    private void CheckBackground(GameObject map, DaytimeSystem clock)
    {
        if (!clock) return;
        var groups = clock.daytimeSprites;
        if (groups == null || !groups.ContainsKey(Daytime.上午))
            Issues.Add(($"{map.name} 未配置切图时使用的上午差分。", map));
        if (groups == null) return;
        foreach (var pair in groups)
        {
            var group = pair.Value;
            if (!group) Issues.Add(($"{map.name} / {pair.Key} 引用为空，切换后可能无背景。", map));
            else if (group == map || !group.transform.IsChildOf(map.transform))
                Issues.Add(($"{map.name} / {pair.Key} 实际指向图外的 {group.name}，请检查默认时段组件。", map));
        }
    }

    private void AddScript(string id, Object obj, string source)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains("..") || id.Contains("\\") || id.StartsWith("/") ||
            !File.Exists($"Assets/Resources/Story/{id}.bytes"))
            Issues.Add(($"{source} 找不到剧本：{id}", obj));
        else if (scripts.Add(id)) pending.Enqueue(id);
    }

    private void ReadScript(string id)
    {
        string path = $"Assets/Resources/Story/{id}.bytes";
        var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var book = new ExcelPackage(stream);
            var sheet = book.Workbook.Worksheets[1];
            int end = sheet?.Dimension?.End.Row ?? 0;
            Files++;
            for (int row = 2; row <= end; row++)
            {
                string location = $"{id} A{row}";
                foreach (var part in sheet.Cells[row, 1].Text.Split('+'))
                {
                    var match = Regex.Match(part.Trim(), @"^(TOMAP|SMALLMAP|DAYTIME|NEXT|BATTLE|SAVE|END)\s*\(([^()]*)\)$");
                    if (!match.Success)
                    {
                        if (Regex.IsMatch(part.Trim(), @"^(TOMAP|SMALLMAP|DAYTIME)\b"))
                            Issues.Add(($"{location} 地图指令格式异常：{part}", asset));
                        continue;
                    }
                    var args = match.Groups[2].Value.Split(',').Select(a => a.Trim()).ToArray();
                    switch (match.Groups[1].Value)
                    {
                        case "SAVE":
                        case "END":
                            if (args.Length == 2 && int.TryParse(args[1], out int value) &&
                                (!progress.TryGetValue(args[0], out int old) || value > old))
                                progress[args[0]] = value;
                            break;
                        case "NEXT": AddScript(args[0], asset, location); break;
                        case "BATTLE":
                            if (args.Length > 1 && args[1] != "") AddScript(args[1], asset, location);
                            break;
                        case "TOMAP":
                            if (args.Length != 1 || !names.Contains(args[0]))
                                Issues.Add(($"{location} 未注册的地图或参数错误：{part}", asset));
                            break;
                        case "SMALLMAP":
                            if (args.Length != 2 || !int.TryParse(args[0], out int key) || key == 0 ||
                                system.SmallMapDict == null || !system.SmallMapDict.TryGetValue(key, out var small) ||
                                !small || (args[1] != "0" && args[1] != "1"))
                                Issues.Add(($"{location} 小地图编号或开关无效：{part}", asset));
                            break;
                        case "DAYTIME":
                            if (args.Length != 1 || !int.TryParse(args[0], out int cost) || cost < 0)
                                Issues.Add(($"{location} 时段参数无效：{part}", asset));
                            break;
                    }
                }
            }
        }
        catch (Exception e) { Issues.Add(($"{id} 读表失败：{e.Message}", asset)); }
    }
}
