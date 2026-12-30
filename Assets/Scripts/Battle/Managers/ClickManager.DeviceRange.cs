using UnityEngine;

public partial class ClickManager
{
    private LineRenderer deviceRangeOutline;
    private MeshRenderer deviceDisc;
    private const int DeviceRangeSegments = 90; // 与现有范围线相同的4度采样间隔。

    private void UpdateDeviceRangeInspection()
    {
        var battle = BattleScene.Ins?.BM;
        var owner = lastHoveredPiece;
        var device = owner as SceneBattleDevice;
        var command = owner != null && device == null ? owner.GetComponent<CommandAura>() : null;
        float radius = device != null ? device.radius : command != null ? command.Radius : 0f;
        if (battle == null || !battle.CanInspectEnemyTargets || GM.Ins.IsTransitioning || battle.HasCombatPresentation ||
            battle.BurstInputPending || battle.moveManager.IsMoving || _isDragging ||
            (_selectedPiece != null && (_selectedPiece.IsUsingSkill || _selectedPiece.isUsingOrder)) ||
            owner == null || !owner.isActiveAndEnabled || owner.gameObject.scene != gameObject.scene ||
            (device != null ? !device.IsInitialized || device.isDead : command == null || !command.IsAvailable) ||
            !(radius > 0f) || float.IsInfinity(radius))
        {
            HideDeviceRangeInspection();
            return;
        }
        if (deviceRangeOutline == null)
        {
            deviceRangeOutline = BattleRangeStyle.CreateLine(transform, "DeviceRangeInspection", true);
            SceneBattleDevice.BindAuraFloors(deviceRangeOutline, Resources.Load<Material>("Battle/DeviceRange"));
            deviceRangeOutline.positionCount = DeviceRangeSegments + 1;
        }
        deviceRangeOutline.gameObject.SetActive(true);
        bool operational = device != null ? device.IsOperational : command.IsOperational;
        var color = !operational ? BattleRangeStyle.Unavailable :
            owner.isPlayerPiece ? BattleRangeStyle.Support : BattleRangeStyle.Attack;
        deviceRangeOutline.startColor = deviceRangeOutline.endColor = color;
        // 直接读取装置判定半径，显示同高度截面；不占用技能范围或改变目标/效果。
        var center = owner.transform.position + Vector3.up * .08f;
        bool newDisc = deviceDisc == null;
        BattleRangeStyle.ShowDisc(ref deviceDisc, transform, center, radius, color, true);
        if (newDisc) SceneBattleDevice.BindAuraFloors(deviceDisc, Resources.Load<Material>("Battle/DeviceRange"));
        for (int i = 0; i <= DeviceRangeSegments; i++)
        {
            float angle = i * Mathf.PI * 2 / DeviceRangeSegments;
            deviceRangeOutline.SetPosition(i, center + radius * new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)));
        }
    }

    private void HideDeviceRangeInspection()
    {
        if (deviceRangeOutline != null) deviceRangeOutline.gameObject.SetActive(false);
        if (deviceDisc != null) deviceDisc.gameObject.SetActive(false);
    }
}
